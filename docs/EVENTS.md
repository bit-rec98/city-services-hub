# Eventos entre servicios (Redis Streams)

Cómo se diseñó y cómo funciona la comunicación asíncrona del proyecto. La decisión de tecnología está en [ADR-002](architecture/decisions/ADR-002-event-bus.md); este documento describe lo implementado. Código: `src/BuildingBlocks/EventBus`.

**Audiencia:** quien agregue un evento, un consumidor, o necesite operar o depurar el bus.

## 1. Resumen

Un servicio **publica** un *evento de integración* cuando algo relevante ocurre ("se agendó un turno"). Otros servicios lo **consumen** sin que el productor los conozca ni los espere. Hoy hay un productor (Medical Appointments) y un consumidor (Notifications).

```mermaid
flowchart LR
    subgraph MA [Medical Appointments]
        H[Handlers: crear, confirmar, cancelar] --> P[RedisStreamEventBus]
    end
    P -- XADD --> S[(Redis<br/>stream events:appointments)]
    S -- XREADGROUP / XAUTOCLAIM --> C
    subgraph NO [Notifications]
        C[RedisStreamConsumer<br/>grupo notifications] --> EH[Manejadores de eventos]
        EH --> DB[(PostgreSQL<br/>notifications_db)]
    end
    C -. fallos repetidos .-> D[(stream events:appointments:dead)]
    U[Paciente] -- GET /api/v1/notifications --> NO
```

Garantías en una línea: **entrega al menos una vez**, orden por stream, reintentos automáticos, stream de fallidos, **publicación de mejor esfuerzo** (sin outbox).

## 2. Flujo de un evento

1. El paciente crea, confirma o cancela un turno por la API. El handler guarda el cambio en PostgreSQL.
2. Con el cambio ya guardado, el handler construye el evento (`AppointmentEventFactory`) y llama a `IEventBus.PublishAsync`.
3. `RedisStreamEventBus` serializa el evento a JSON y lo agrega al stream `events:appointments` (`XADD`). Si Redis falla, registra el error y **no** lo propaga: la petición HTTP sigue siendo exitosa.
4. En Notifications, `RedisStreamConsumer` lee el stream con su grupo `notifications` (`XREADGROUP`), busca el manejador según el tipo del evento y lo invoca en un ámbito de DI nuevo.
5. El manejador crea una notificación in-app para el paciente en PostgreSQL. Si no falla, el consumidor confirma el mensaje (`XACK`).
6. El paciente ve la notificación en `GET /api/v1/notifications`.

Si el manejador lanza una excepción, el mensaje **no** se confirma: queda pendiente y se reintenta (sección 5).

## 3. Piezas

| Pieza | Dónde | Qué hace |
|---|---|---|
| `IntegrationEvent` | `Abstractions/` | Base de todos los eventos: `Id`, `CreationDate`, `EventType`. |
| `[EventTopic("...")]` | `Abstractions/` | Declara el tema del evento; define en qué stream se guarda. |
| `IEventBus` | `Abstractions/` | Publicar (`PublishAsync`). Es lo único que usa un productor. |
| `IIntegrationEventHandler<TEvent>` | `Abstractions/` | Contrato de un manejador (`HandleAsync`). |
| Contratos de turnos | `Contracts/AppointmentEvents.cs` | `AppointmentCreated/Confirmed/Cancelled/Rescheduled/Completed/NoShowIntegrationEvent`. Son el formato público del mensaje. |
| `RedisStreamEventBus` | raíz | Implementación de `IEventBus` sobre `XADD`. |
| `RedisStreamConsumer` | raíz | `BackgroundService` que consume, confirma, reintenta y mueve a fallidos. |
| `EventHandlerRegistry` | raíz | Qué manejadores atienden cada tipo de evento; lo llena `AddEventHandler`. |
| `EventBusOptions` | raíz | Configuración (sección `EventBus`). |
| `EventBusServiceCollectionExtensions` | raíz | `AddRedisStreamEventBus`, `AddEventHandler`, `AddRedisStreamEventConsumer`. |

El productor (Medical Appointments) depende de `IEventBus`. El consumidor (Notifications) depende de `IIntegrationEventHandler<TEvent>`. Ninguno referencia al otro: solo comparten los contratos de `BuildingBlocks/EventBus/Contracts`.

## 4. Formato de los datos en Redis

### Streams

| Clave | Contenido |
|---|---|
| `events:<tema>` (p. ej. `events:appointments`) | Eventos publicados. Se recorta a ~`MaxStreamLength` entradas (aproximado). |
| `events:<tema>:dead` | Eventos que fallaron `MaxDeliveryAttempts` veces. Mismo recorte. |

Cada **entrada** del stream tiene estos campos:

| Campo | Ejemplo | Uso |
|---|---|---|
| `type` | `AppointmentCreatedIntegrationEvent` | Elige el manejador y el tipo a deserializar. |
| `id` | `7fc0d065-…` | Id del evento (trazabilidad). |
| `occurredOn` | `2026-12-01T16:08:17.0000000Z` | Momento de creación (UTC). |
| `payload` | `{"appointmentId":"…", …}` | El evento en JSON (camelCase). |

Las entradas del stream de fallidos agregan `error`, `originalEntryId`, `attempts` y `failedAt`.

### Evento de ejemplo

```json
{
  "appointmentId": "3d2f…",
  "patientId": "b853…",
  "doctorName": "Dr./Dra. Ana Garcia",
  "healthCenterName": "Centro 1",
  "scheduledDate": "2026-12-15T00:00:00",
  "startTime": "10:30",
  "id": "7fc0d065-e7f2-488a-9a74-9ccc3a99a1f4",
  "creationDate": "2026-12-01T16:08:17.512Z"
}
```

`AppointmentCancelledIntegrationEvent` agrega `reason`.

### Compatibilidad del contrato

Los eventos son una API pública entre servicios: **agregar campos es compatible** (los consumidores ignoran lo que no conocen), pero **no se cambia el significado** de un campo existente ni se renombra. Para un cambio incompatible se crea un tipo de evento nuevo.

## 5. Entrega, reintentos y fallidos

| Situación | Qué ocurre |
|---|---|
| El manejador termina bien | `XACK`; el mensaje sale de la lista de pendientes. |
| El manejador lanza una excepción | Sin `XACK`: queda **pendiente**. Pasados `ClaimIdleSeconds` otro ciclo lo reclama (`XAUTOCLAIM`) y lo reintenta. |
| Falla `MaxDeliveryAttempts` veces | Se copia a `events:<tema>:dead` con el error y se confirma. No se reintenta más. |
| El servicio se cae a mitad de un mensaje | El mensaje queda pendiente; al volver (o en otra instancia) se reclama pasado `ClaimIdleSeconds`. |
| Llega un tipo de evento sin manejador en este servicio | Se confirma y se ignora (lo consumirá otro servicio). |
| El payload no se puede deserializar | Cuenta como fallo: se reintenta y termina en fallidos. |
| Redis no responde | El consumidor registra el error y reintenta cada 5 s; al volver Redis continúa solo. |

### Consecuencias de "al menos una vez"

- **Los manejadores deben ser idempotentes.** Un evento puede entregarse más de una vez (reintentos, reclamo tras una caída). Los manejadores de Notifications consultan antes si ya existe una notificación con la misma referencia (el turno) y plantilla (el tipo de evento) y, si existe, no crean otra.
- Si un servicio tiene varios manejadores para un mismo evento y uno falla, **se reintentan todos**.
- El orden se mantiene por stream en la primera entrega; un mensaje que se reintenta puede procesarse después de otros posteriores.

## 6. Grupos de consumidores

Cada servicio usa **su propio grupo** (`notifications` para Notifications). Efecto:

- Cada servicio recibe **todos** los eventos del tema, independientemente de los demás.
- Varias instancias del mismo servicio comparten el grupo y **se reparten** los mensajes.
- Un grupo nuevo empieza **desde el principio del stream retenido**: un servicio que se despliega más tarde procesa el historial. Sus manejadores deben tolerarlo.

## 7. Configuración

La conexión es `ConnectionStrings:Redis` (con contraseña en Docker Compose: `redis:6379,password=…`). El resto, en la sección `EventBus`:

| Clave | Por defecto | Descripción |
|---|---|---|
| `ConsumerGroup` | el que indica el servicio (`notifications`) | Grupo de consumidores. Solo aplica a quien consume. |
| `ConsumerName` | `<máquina>-<8 hex>` | Nombre de la instancia dentro del grupo. |
| `MaxStreamLength` | 10000 | Recorte aproximado de cada stream. |
| `BatchSize` | 10 | Mensajes por ciclo y stream. |
| `PollIntervalMilliseconds` | 1000 | Espera entre ciclos si no hubo mensajes. |
| `ClaimIdleSeconds` | 30 | Tiempo sin confirmar antes de reclamar un mensaje. |
| `MaxDeliveryAttempts` | 5 | Intentos antes de pasar a fallidos. |
| `RedisTimeoutMilliseconds` | 2000 | Timeout de conexión y operaciones. |

Variables de entorno: `EventBus__ClaimIdleSeconds=10`, etc.

## 8. Cómo extenderlo

### Agregar un evento nuevo

1. Define el evento en `BuildingBlocks/EventBus/Contracts` como `record` que hereda de `IntegrationEvent`, con `[EventTopic("tema")]` (o de una base que lo tenga). Usa propiedades `init`/`required`.
2. En el productor, inyecta `IEventBus` y publica **después** de guardar: `await _eventBus.PublishAsync(evento, ct)`. Registra el bus con `services.AddRedisStreamEventBus(configuration)`.

### Agregar un consumidor

1. Implementa `IIntegrationEventHandler<TEvent>` (idempotente). Se resuelve desde DI en un ámbito por mensaje, así que puede inyectar servicios *scoped* (DbContext, MediatR).
2. Regístralo: `services.AddEventHandler<TEvent, TuManejador>()`.
3. Registra el consumidor una vez por servicio, con un grupo propio: `services.AddRedisStreamEventConsumer(configuration, consumerGroup: "mi-servicio")`.
4. Si el servicio es nuevo en el compose, dale la conexión a Redis (`ConnectionStrings__Redis`).

Ejemplo real: `Notifications.Application/Events/AppointmentNotificationHandlers.cs` y su registro en `Notifications.Application/DependencyInjection.cs`.

## 9. Operación y depuración

Con Docker Compose (la contraseña es `REDIS_PASSWORD` de tu `.env`):

```bash
docker compose exec -e REDISCLI_AUTH=<REDIS_PASSWORD> redis redis-cli XLEN events:appointments
docker compose exec -e REDISCLI_AUTH=<REDIS_PASSWORD> redis redis-cli XRANGE events:appointments - + COUNT 5
docker compose exec -e REDISCLI_AUTH=<REDIS_PASSWORD> redis redis-cli XINFO GROUPS events:appointments
docker compose exec -e REDISCLI_AUTH=<REDIS_PASSWORD> redis redis-cli XPENDING events:appointments notifications
docker compose exec -e REDISCLI_AUTH=<REDIS_PASSWORD> redis redis-cli XRANGE events:appointments:dead - +
```

Qué mirar:

- **`XINFO GROUPS`:** `lag` (mensajes sin leer) y `pending` (leídos sin confirmar). En régimen normal ambos son 0.
- **`XPENDING`:** mensajes atascados y cuántas veces se entregaron.
- **`events:<tema>:dead`:** eventos que no se pudieron procesar; el campo `error` dice por qué. No se reprocesan solos: hay que corregir la causa y volver a publicarlos a mano.
- **Logs:** el publicador registra `Evento … publicado en events:…` (nivel Information) o `No se pudo publicar…` (Error, con el id del evento). El consumidor registra `procesado`, los reintentos (Warning) y el paso a fallidos (Error).

## 10. Limitaciones conocidas

- **Sin outbox.** Entre guardar el turno y publicar el evento hay una ventana: si el proceso muere ahí, o Redis no responde en ese momento, el evento **se pierde** (queda registrado en el log con su id). Los turnos ya guardados no se revierten. Con Redis caído, cada operación que publica tarda unos 2 a 3 segundos más (`RedisTimeoutMilliseconds`) en responder.
- **Durabilidad limitada a la de Redis.** Docker Compose activa `appendonly`, pero una caída puede perder los últimos segundos de escritura. Los streams se recortan: no son un almacén de eventos.
- **Los fallidos no se reprocesan automáticamente.**
- **Un solo tema** (`appointments`) y un solo consumidor reales; el diseño admite más, pero no se probó con varios servicios consumiendo a la vez más allá de las pruebas.
- **Idempotencia sin restricción en base de datos:** la deduplicación de Notifications es una consulta previa; con dos instancias procesando el mismo mensaje a la vez podría crearse un duplicado. No ocurre con una instancia y reclamo secuencial.
- Los eventos de dominio de los agregados (`Appointment.DomainEvents`) siguen sin despacharse: lo que se publica son eventos de integración construidos de forma explícita en los handlers.
- Solo los eventos de turnos están implementados; Identity no publica eventos.

## 11. Cómo está probado

| Proyecto | Qué cubre | Requiere |
|---|---|---|
| `EventBus.Tests` (unitarias) | Temas, registro de manejadores, registro en DI, publicación (que un fallo de Redis no lance excepción). | Nada |
| `EventBus.Tests` (integración) | Redis real: entrega con todos los datos y confirmación, historial para un grupo nuevo, reintentos tras fallos, stream de fallidos, un ejemplar por grupo, eventos sin manejador, orden. | Docker |
| `MedicalAppointments.IntegrationTests` | Que crear, confirmar y cancelar publican el evento correcto en el stream, en orden y con el motivo, y que las peticiones rechazadas no publican nada. | Docker |
| `Notifications.IntegrationTests` | De punta a punta dentro de Notifications: un evento en Redis termina como notificación visible por HTTP; entrega duplicada = una notificación; ciclo de vida completo; aislamiento por paciente. | Docker |

Además, la prueba de humo del compose (`scripts/smoke-test.sh`, en CI) recorre el flujo completo con todos los servicios en contenedores: crear, confirmar y cancelar un turno produce tres notificaciones. Se comprobó manualmente que con Notifications detenido los eventos quedan pendientes y que, al reiniciarlo, los procesa (la ventaja de Streams sobre Pub/Sub), y que con Redis detenido y reiniciado la reserva sigue funcionando y el consumidor se recupera. Esas dos comprobaciones manuales no están automatizadas.
