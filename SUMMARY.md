# Estado de implementación

Resumen verificable del estado del proyecto. Cada afirmación se contrastó con el código de la rama `development` (compilación y pruebas del backend, lint y build del frontend). Lo que **no** se pudo verificar está indicado como tal.

## Verificado

| Comprobación | Resultado |
|---|---|
| `dotnet build CityServicesHub.sln` (Release, reconstrucción completa) | Correcto, **0 advertencias** |
| `dotnet test CityServicesHub.sln` | Correcto: 221 pruebas unitarias (Identity 63, Medical Appointments 102, Notifications 15, Security 20, EventBus 10, Auditing 11) y 136 de integración con PostgreSQL y Redis en Docker (Appointments 98, Identity 23, Notifications 8, EventBus 7) |
| `npm run lint`, `npm test` y `npm run build` en `src/WebApp` | Correcto; 35 pruebas de componentes (reserva, detalle del turno, notificaciones, utilidades) con la API simulada, `npm audit` en 0 |
| Formas de respuesta que usa el frontend contra el stack real (centros, médicos, franjas, notificaciones, auditoría) | Coinciden con los tipos del frontend (comprobado con `curl` sobre el compose) |
| `docker compose config` con un `.env` completo / sin `.env` | Valida / falla indicando la variable faltante |
| `docker compose up -d --build` (7 imágenes) y `scripts/smoke-test.sh` | Las imágenes se construyen y el stack arranca sin errores en los registros. La prueba de humo pasa **45 comprobaciones** también al repetirla sobre el mismo stack: servicios sanos, registro y login con Redis, médicos y franjas, reglas de reserva (franja ocupada `409`, fuera de horario `400`), reprogramación, aislamiento entre usuarios y roles (`403`), cuentas de personal de demostración, búsqueda de turnos, completar/ausencia antes de tiempo (`400`), el administrador crea centro, médico y horario y el paciente reserva con ellos, 5 notificaciones por eventos, SPA y proxy de Nginx. Con un servicio caído la prueba falla |
| Notifications reiniciado con eventos pendientes | Al volver, procesó los 3 eventos publicados mientras estaba caído (sin pendientes): la ventaja de Streams sobre Pub/Sub, comprobada en el compose |
| Job «Compose Smoke Test» de CI | Pasó en GitHub en el pull request #12 y en el push a `development` (la versión ampliada con administración se ejecutará con el próximo pull request) |
| Script `scripts/init-databases.sh` en un contenedor `postgres:17-alpine` | Crea un rol y una base por servicio; cada rol solo puede conectarse a su base |
| Arranque de cada servicio sin `JwtSettings__SecretKey` | Falla al iniciar |
| Appointments API sobre PostgreSQL y Redis reales (migraciones al arrancar, rol de mínimo privilegio) | 98 pruebas de integración: autenticación, validación, **reglas de reserva** (horario, franjas, centro/médico activos, especialidad, pasado, 90 días, conflicto del médico y del paciente), médicos y franjas libres, propiedad de los turnos, reprogramar, completar y ausencia (adelantando el reloj), **administración del catálogo por rol** (401/403/200, validación, duplicados, persistencia, bloqueos por turnos pendientes, recorrido completo de crear un centro a que un paciente reserve), búsqueda con filtros y paginación, eventos publicados, datos de demostración y **auditoría** (operaciones de administración, accesos denegados por rol, lectura de turnos ajenos, consulta del registro por rol y filtros, y que `UPDATE`/`DELETE` sobre el historial sean rechazados por la base) |
| Identity API sobre PostgreSQL y Redis reales | 23 pruebas de integración: registro (tipos de documento, duplicados `409`, contraseña débil), login con tokens y refresh token persistido, sin enumeración de cuentas, bloqueo tras 5 intentos, `GET /auth/me`, `GET /auth/{id}` solo para administradores, roles guardados, cuentas de demostración (login con su rol, sin duplicar, sin contraseña no se crean) y 2FA (nunca se acepta un código) |
| Migraciones | Las tres se aplican en una base vacía; el gateway usa el destino sobrescrito por variable de entorno |
| Bus de eventos (Redis Streams) | 10 pruebas unitarias y 7 de integración con un Redis real: entrega con todos los datos y confirmación, historial para un grupo nuevo, reintentos tras fallos del manejador, stream de fallidos tras el máximo de intentos, un ejemplar por grupo, eventos sin manejador, orden. Sin el `XACK`, 2 de las 7 de integración fallan |
| Notifications con su consumidor | 8 pruebas de integración: un evento en Redis se convierte en notificación visible por HTTP, la entrega duplicada no crea otra (restricción única por evento), ciclo de vida completo, reprogramación/completado/ausencia, dos reprogramaciones = dos notificaciones, aislamiento por paciente |
| Flujo completo manual (Appointments + Notifications reales, PostgreSQL, Redis con contraseña) | Crear, confirmar y cancelar un turno produce 3 notificaciones, sin pendientes ni fallidos. Con Redis detenido la reserva responde 201 en 2 a 3 s y el error se registra; al volver Redis, el consumidor se recupera solo y entrega los eventos nuevos (el publicado durante la caída se pierde). Esta comprobación no está automatizada |

**No verificado:** la interfaz web en un navegador (la prueba de humo comprueba que se sirve la SPA y que el proxy funciona, pero no usa la interfaz), la ejecución en GitHub de la versión ampliada del job «Compose Smoke Test», el reloj de zona horaria de Argentina en un servidor real (las pruebas usan UTC), y cualquier despliegue fuera de Docker Compose local. Las pruebas de integración se ejecutaron localmente con `postgres:17-alpine` y `redis:7-alpine`; en CI, con los valores por defecto (`postgres:15-alpine`, `redis:7-alpine`), también pasaron en el pull request del bus de eventos.

## Estado por componente

| Componente | Estado | Detalle |
|---|---|---|
| Identity API | Parcial | Registro, login, `GET /auth/me` y `GET /auth/{id}` (administradores); cuentas de personal de demostración. Sin refresco de tokens, logout, recuperación de contraseña, verificación de 2FA ni API para asignar roles. |
| Medical Appointments API | Completa para el MVP | Reservar con reglas de negocio, franjas libres, médicos, consultar, listar, confirmar, reprogramar y cancelar (publican eventos); administración de centros, médicos y horarios, búsqueda, completar y ausencias, con roles ([docs/ADMIN.md](docs/ADMIN.md)). Auditoría de accesos ([docs/AUDITING.md](docs/AUDITING.md)). Sin recordatorios. |
| Notifications API | Parcial | Listar, contar no leídas y marcar como leídas; crea notificaciones in-app al consumir los eventos de turnos. Los senders de email, SMS y push son stubs. Está en `docker-compose.yml`. Notifica agendado, reprogramado, confirmado, cancelado, completado y ausencia. |
| API Gateway (YARP) | Parcial | Rutas y rate limiting configurados; destinos en `localhost` (el compose los sobrescribe con los nombres de servicio). |
| Bus de eventos | Implementado | Redis Streams: Appointments publica, Notifications consume ([docs/EVENTS.md](docs/EVENTS.md)). Un productor y un consumidor. |
| Frontend | Parcial | Login, registro, panel con datos reales, reserva (especialidad → centro → médico → franja), detalle con confirmar, reprogramar y cancelar, y notificaciones con contador. **Sin pantallas de administración ni de auditoría** y sin refresco de sesión. |
| Legislative, HR, Tax, Document Management, Citizen Portal | Planificado | No existe código. |

## Limitaciones conocidas

**Para ejecutar el sistema completo**

- El primer arranque descarga más de 1 GB de imágenes base y compila todo. El compose es de demostración/desarrollo: `ASPNETCORE_ENVIRONMENT=Development`, datos de demostración activados y puertos de los servicios expuestos.
- Hay una API para administrar el catálogo de turnos y consultar la auditoría ([docs/ADMIN.md](docs/ADMIN.md)), pero **ninguna pantalla** (el frontend no la usa) y **no hay API para asignar roles**: las cuentas de personal salen de los datos de demostración o de la base.

**Seguridad**

- 2FA no está implementado: no hay verificación de códigos ni flujo para habilitarlo. Por seguridad, `LoginCommandHandler` rechaza siempre el login de un usuario con 2FA habilitado (no acepta ningún código).
- El frontend guarda `accessToken` y `refreshToken` en `localStorage` (expuestos ante XSS).
- El rate limiting del gateway usa el encabezado `X-Real-IP` enviado por el cliente.
- Dependencias: `npm audit` y los avisos de NuGet están en 0 en este momento (se eliminó AutoMapper, sin uso, y se actualizó el lockfile). No hay escaneo automático en CI, así que pueden volver a aparecer.
- `GET /api/v1/healthcenters` es público (datos de referencia).
- Los roles viajan en el token: un rol concedido o retirado rige cuando se renueva (hasta `JwtSettings:ExpirationMinutes`); no hay revocación.
- El personal de salud (`HealthWorker`) puede buscar los turnos de cualquier paciente (datos de salud). Está permitido a propósito ([ADR-003](docs/architecture/decisions/ADR-003-admin-areas-and-roles.md)) y cada acceso queda en el registro de auditoría de solo agregar ([ADR-004](docs/architecture/decisions/ADR-004-access-auditing.md)). Límites: el registro solo lo protege contra la aplicación (el dueño de la base puede quitar el disparador), se guarda aparte de la operación (sin *outbox*), no tiene política de retención, y **Identity y Notifications todavía no lo usan** (p. ej. `GET /auth/{id}`).
- Las cuentas de demostración usan la contraseña `DEMO_USERS_PASSWORD` del `.env`: solo para demo.
- Los tokens se firman con HS256 y una clave compartida por todos los servicios.

**Frontend y API desalineados**

- `/auth/refresh`, `/auth/forgot-password` y `/auth/reset-password` no existen en la API.
- Las pantallas de turnos y notificaciones ya usan la API real. Al vencer o ser inválido el token, el frontend cierra la sesión y vuelve al login (no hay refresco). La interfaz **no se ha probado en un navegador real**: solo con pruebas de componentes que simulan la API.

**Eventos**

- **Sin outbox:** si el proceso muere entre guardar un turno y publicar su evento, o Redis no responde en ese instante, el evento se pierde (queda en el log). Con Redis caído, cada operación que publica tarda 2 a 3 s más.
- Los eventos que fallan repetidamente van al stream `events:appointments:dead`; no se reprocesan solos.
- Los eventos de dominio de los agregados siguen sin despacharse (lo que se publica son eventos de integración explícitos). Identity no publica eventos.
- Redis guarda los eventos con `appendonly`, pero una caída puede perder los últimos segundos de escritura.

**Código duplicado o sin uso**

- `src/ApiGateway/ApiGateway/` es una copia con Ocelot fuera de la solución; la que se ejecuta es `src/ApiGateway/` (YARP).
- `src/Shared/Common` duplica tipos de `BuildingBlocks/Common`, solo lo usa el repositorio genérico de Medical Appointments y no forma parte de la solución.
- Medical Appointments tiene dos `DbContext` (uno sin uso) y dos Dockerfiles (el de `Services/MedicalAppointments/` es una copia sin uso).
- `scripts/init-databases.sql` no se usa: el compose monta `init-databases.sh`.

**Otras**

- `TreatWarningsAsErrors` sigue desactivado aunque la compilación ya no tiene advertencias (se puede activar sin romper nada); el lint y la comprobación de formato en CI no bloquean el pipeline (`continue-on-error`).
- No hay pruebas de navegador (extremo a extremo) del frontend ni pruebas propias del gateway.
- `AuthResponseDto.ExpiresAt` está fijado a una hora, aunque la expiración del token se configura con `JwtSettings:ExpirationMinutes`.

## Documentación relacionada

- [README](README.md)
- [Arquitectura](docs/ARCHITECTURE.md)
- [API](docs/API.md)
- [Eventos entre servicios](docs/EVENTS.md)
- [Decisiones de arquitectura (ADR)](docs/architecture/decisions/)
- [Guía de desarrollo](docs/DEVELOPMENT.md)
