# Estado de implementación

Resumen verificable del estado del proyecto. Cada afirmación se contrastó con el código de la rama `development` (compilación y pruebas del backend, lint y build del frontend). Lo que **no** se pudo verificar está indicado como tal.

## Verificado

| Comprobación | Resultado |
|---|---|
| `dotnet build CityServicesHub.sln` | Correcto (con advertencias de dependencias vulnerables, ver más abajo) |
| `dotnet test CityServicesHub.sln` | Correcto: pruebas unitarias (Identity, Medical Appointments, Notifications, Security y EventBus) y de integración (Identity, Medical Appointments, Notifications y EventBus, con PostgreSQL y Redis en Docker) |
| `npm run lint` y `npm run build` en `src/WebApp` | Correcto |
| `docker compose config` con un `.env` completo / sin `.env` | Valida / falla indicando la variable faltante |
| `docker compose up -d --build` (7 imágenes, incluida la de Notifications) y `scripts/smoke-test.sh` | Las imágenes se construyen y el stack arranca sin errores en los registros (solo avisos habituales de contenedor). La prueba de humo pasa las 30 comprobaciones: servicios sanos, registro y login con Redis, centros de demostración, reserva de un turno, aislamiento entre usuarios, 3 notificaciones por eventos, SPA y proxy de Nginx al gateway. Con Notifications detenido la prueba falla (5 comprobaciones, código 1) |
| Notifications reiniciado con eventos pendientes | Al volver, procesó los 3 eventos publicados mientras estaba caído (sin pendientes): la ventaja de Streams sobre Pub/Sub, comprobada en el compose |
| Job «Compose Smoke Test» de CI | Añadido; **su primera ejecución en GitHub aún no se ha observado** |
| Script `scripts/init-databases.sh` en un contenedor `postgres:17-alpine` | Crea un rol y una base por servicio; cada rol solo puede conectarse a su base |
| Arranque de cada servicio sin `JwtSettings__SecretKey` | Falla al iniciar |
| Appointments API sobre PostgreSQL y Redis reales (migraciones al arrancar, rol de mínimo privilegio, JWT firmados con la clave de prueba) | 24 pruebas de integración automatizadas: 401 sin token o con firma alterada, validación 400, paciente tomado del token, 404/403 sobre turnos ajenos, acceso de administrador, 409 por horario ocupado, confirmar y cancelar, `patient/me`, listado público de centros, y los eventos publicados en Redis (crear, confirmar y cancelar; nada al rechazar) |
| Identity API sobre PostgreSQL y Redis reales | 17 pruebas de integración automatizadas: registro (todos los tipos de documento, duplicados 409, contraseña débil), login con tokens y refresh token persistido, respuesta idéntica para contraseña errónea y email inexistente, bloqueo tras 5 intentos, `GET /auth/me`, restricción de `GET /auth/{id}` a administradores, 2FA (se pide el código y nunca se acepta). Con el bug del refresh token reintroducido, 3 de ellas fallan |
| Migraciones | Las tres se aplican en una base vacía; el gateway usa el destino sobrescrito por variable de entorno |
| Bus de eventos (Redis Streams) | 10 pruebas unitarias y 7 de integración con un Redis real: entrega con todos los datos y confirmación, historial para un grupo nuevo, reintentos tras fallos del manejador, stream de fallidos tras el máximo de intentos, un ejemplar por grupo, eventos sin manejador, orden. Sin el `XACK`, 2 de las 7 de integración fallan |
| Notifications con su consumidor | 6 pruebas de integración: un evento en Redis se convierte en notificación visible por HTTP, la entrega duplicada no crea otra, ciclo de vida completo (3), aislamiento por paciente |
| Flujo completo manual (Appointments + Notifications reales, PostgreSQL, Redis con contraseña) | Crear, confirmar y cancelar un turno produce 3 notificaciones, sin pendientes ni fallidos. Con Redis detenido la reserva responde 201 en 2 a 3 s y el error se registra; al volver Redis, el consumidor se recupera solo y entrega los eventos nuevos (el publicado durante la caída se pierde). Esta comprobación no está automatizada |

**No verificado:** la interfaz web en un navegador (la prueba de humo comprueba que se sirve la SPA y que el proxy funciona, pero no usa la interfaz), la primera ejecución en GitHub del job «Compose Smoke Test», y cualquier despliegue fuera de Docker Compose local. Las pruebas de integración se ejecutaron localmente con `postgres:17-alpine` y `redis:7-alpine`; en CI, con los valores por defecto (`postgres:15-alpine`, `redis:7-alpine`), también pasaron en el pull request del bus de eventos.

## Estado por componente

| Componente | Estado | Detalle |
|---|---|---|
| Identity API | Parcial | Registro, login, `GET /auth/me` y `GET /auth/{id}` (administradores). Sin refresco de tokens, logout, recuperación de contraseña ni verificación de 2FA. |
| Medical Appointments API | Parcial | Crear, consultar, listar por paciente, confirmar y cancelar turnos (publican eventos); listar centros de salud. Sin reprogramar, completar, médicos ni horarios disponibles por API. |
| Notifications API | Parcial | Listar, contar no leídas y marcar como leídas; crea notificaciones in-app al consumir los eventos de turnos. Los senders de email, SMS y push son stubs. Está en `docker-compose.yml` (imagen sin construir). |
| API Gateway (YARP) | Parcial | Rutas y rate limiting configurados; destinos en `localhost` (el compose los sobrescribe con los nombres de servicio). |
| Bus de eventos | Implementado | Redis Streams: Appointments publica, Notifications consume ([docs/EVENTS.md](docs/EVENTS.md)). Un productor y un consumidor. |
| Frontend | Parcial | Login, registro, panel y turnos; ver incompatibilidades abajo. |
| Legislative, HR, Tax, Document Management, Citizen Portal | Planificado | No existe código. |

## Limitaciones conocidas

**Para ejecutar el sistema completo**

- El primer arranque descarga más de 1 GB de imágenes base y compila todo. El compose es de demostración/desarrollo: `ASPNETCORE_ENVIRONMENT=Development`, datos de demostración activados y puertos de los servicios expuestos.
- No hay API para administrar médicos ni centros de salud: solo existen los datos de demostración (ver [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md#datos-de-demostración)).

**Seguridad**

- 2FA no está implementado: no hay verificación de códigos ni flujo para habilitarlo. Por seguridad, `LoginCommandHandler` rechaza siempre el login de un usuario con 2FA habilitado (no acepta ningún código).
- El frontend guarda `accessToken` y `refreshToken` en `localStorage` (expuestos ante XSS).
- El rate limiting del gateway usa el encabezado `X-Real-IP` enviado por el cliente.
- Dependencias: `npm audit` y los avisos de NuGet están en 0 en este momento (se eliminó AutoMapper, sin uso, y se actualizó el lockfile). No hay escaneo automático en CI, así que pueden volver a aparecer.
- `GET /api/v1/healthcenters` es público (datos de referencia).
- Los tokens se firman con HS256 y una clave compartida por todos los servicios.

**Frontend y API desalineados**

- `/auth/refresh`, `/auth/forgot-password` y `/auth/reset-password` no existen en la API.
- La página de turnos llama a `/doctors` y `/appointments/available-slots`, que no existen.

**Eventos**

- **Sin outbox:** si el proceso muere entre guardar un turno y publicar su evento, o Redis no responde en ese instante, el evento se pierde (queda en el log). Con Redis caído, cada operación que publica tarda 2 a 3 s más.
- Los eventos que fallan repetidamente van al stream `events:appointments:dead`; no se reprocesan solos.
- La deduplicación de Notifications es una consulta previa, sin restricción única en la base: con varias instancias del consumidor procesando el mismo mensaje a la vez podría duplicarse una notificación.
- Los eventos de dominio de los agregados siguen sin despacharse (lo que se publica son eventos de integración explícitos). Identity no publica eventos.
- Redis guarda los eventos con `appendonly`, pero una caída puede perder los últimos segundos de escritura.

**Código duplicado o sin uso**

- `src/ApiGateway/ApiGateway/` es una copia con Ocelot fuera de la solución; la que se ejecuta es `src/ApiGateway/` (YARP).
- `src/Shared/Common` duplica tipos de `BuildingBlocks/Common`, solo lo usa el repositorio genérico de Medical Appointments y no forma parte de la solución.
- Medical Appointments tiene dos `DbContext` (uno sin uso) y dos Dockerfiles (el de `Services/MedicalAppointments/` es una copia sin uso).
- `scripts/init-databases.sql` no se usa: el compose monta `init-databases.sh`.

**Otras**

- `TreatWarningsAsErrors` está desactivado; el lint y la comprobación de formato en CI no bloquean el pipeline (`continue-on-error`).
- No hay pruebas automatizadas del frontend ni del gateway.
- `AuthResponseDto.ExpiresAt` está fijado a una hora, aunque la expiración del token se configura con `JwtSettings:ExpirationMinutes`.

## Documentación relacionada

- [README](README.md)
- [Arquitectura](docs/ARCHITECTURE.md)
- [API](docs/API.md)
- [Eventos entre servicios](docs/EVENTS.md)
- [Decisiones de arquitectura (ADR)](docs/architecture/decisions/)
- [Guía de desarrollo](docs/DEVELOPMENT.md)
