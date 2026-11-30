# Documentación de la API

Esta guía describe las rutas implementadas hoy. La fuente de verdad es el código de los controladores y Swagger (disponible solo en `Development`). Lo planificado y no implementado se indica como tal. Estado general: [SUMMARY.md](../SUMMARY.md).

## Información general

| | |
|---|---|
| Versión | `v1`, incluida en la ruta: `/api/v1/...` |
| Contenido | `application/json` |
| Autenticación | JWT Bearer (HS256), emitido por Identity. Cabecera `Authorization: Bearer <token>` |
| Base URL por el gateway | `http://localhost:5000` |
| Base URL directa (Docker Compose) | Identity `http://localhost:5001`, Medical Appointments `http://localhost:5002`, Notifications `http://localhost:5003` |
| Swagger (solo `Development`) | `/swagger` en cada servicio |
| Health check | `GET /health` en cada servicio y en el gateway |

> **Nota sobre el gateway:** en `appsettings.json` sus destinos son `localhost:5001` (Identity), `localhost:5002` (Medical Appointments) y `localhost:5003` (Notifications), válidos con los servicios fuera de Docker. `docker-compose.yml` los sobrescribe con `identity-api`, `appointments-api` y `notifications-api`.

### Rutas del gateway

El gateway reenvía sin reescribir la ruta:

| Ruta | Servicio |
|---|---|
| `/api/v1/auth/**` | Identity |
| `/api/v1/users/**` | Identity (hoy no existen endpoints bajo esta ruta) |
| `/api/v1/appointments/**`, `/api/v1/healthcenters/**`, `/api/v1/doctors/**` | Medical Appointments |
| `/api/v1/admin/appointments/**` | Medical Appointments (administración del tema «turnos») |
| `/api/v1/notifications/**` | Notifications |

Límites por cliente: 10 solicitudes por segundo y 100 por minuto en general, y 5 por minuto en rutas que terminan en `/auth/login`. Al excederlos responde `429`.

### Token

El token contiene los claims `sub` (id de usuario), `email`, `jti`, `iat` y un claim `role` por cada rol. Se valida emisor (`CityServicesHub`), audiencia (`CityServicesHub`), expiración y firma, y solo se acepta HS256. Expira a los `JwtSettings:ExpirationMinutes` (60 por defecto). Roles disponibles: `Citizen`, `MunicipalEmployee`, `HealthWorker`, `TaxAgent`, `HRManager`, `LegislativeStaff`, `Administrator`, `SuperAdmin`. Qué rol puede hacer qué en el tema «turnos»: ver [ADMIN.md](ADMIN.md).

### Enums en JSON

Los enums de las peticiones aceptan su **nombre** o su **número**: `"dayOfWeek": "Monday"` y `"dayOfWeek": 1` son equivalentes. `specialty` y `attentionType` de los turnos siguen aceptando números. Las respuestas devuelven los nombres como texto.

### Errores

Las respuestas de error de los controladores tienen la forma `{ "message": "..." }`. En Identity, las excepciones no controladas pasan por un middleware que responde `{ "message": "...", "code": "...", "errors": { "campo": ["..."] } }` (`code` y `errors` pueden faltar). Los errores internos nunca devuelven detalles de la implementación.

| Código | Cuándo |
|---|---|
| 400 | Datos inválidos o regla de negocio incumplida |
| 401 | Falta el token, o es inválido o expiró |
| 403 | Autenticado pero sin permiso (rol insuficiente) |
| 404 | El recurso no existe, **o no pertenece al usuario** (ver Medical Appointments) |
| 409 | Conflicto (email o documento ya registrados, horario ocupado, código o matrícula repetidos, turnos pendientes que impiden un cambio) |
| 429 | Rate limit excedido |
| 500 | Error inesperado |

## Identity — `/api/v1/auth`

### `POST /api/v1/auth/register` (anónimo)

Registra un usuario.

```json
{
  "firstName": "Juan",
  "lastName": "Pérez",
  "email": "juan.perez@example.com",
  "documentNumber": "12345678",
  "documentType": 0,
  "password": "<contraseña>",
  "confirmPassword": "<contraseña>"
}
```

- `documentType`: `0` DNI, `1` CUIT, `2` CUIL, `3` Passport, `4` ForeignId.
- `documentNumber`: 7 u 8 dígitos. `email`: formato válido, máximo 256 caracteres. Nombre y apellido: obligatorios, máximo 100.
- `password`: mínimo 8 caracteres, con mayúscula, minúscula, número y carácter especial; `confirmPassword` debe coincidir.
- Respuestas: `201` con el usuario (`UserDto`), `400` datos inválidos, `409` email o documento ya registrados.

### `POST /api/v1/auth/login` (anónimo)

```json
{ "email": "juan.perez@example.com", "password": "<contraseña>", "twoFactorCode": null }
```

- `200`: `{ "user": UserDto, "accessToken": "...", "refreshToken": "...", "expiresAt": "..." }`.
- `200` con `{ "requiresTwoFactor": true, "message": "..." }` si el usuario tiene 2FA habilitado y no envió código.
- `401` credenciales inválidas, cuenta bloqueada o inactiva, o un usuario con 2FA habilitado que envía un código: **la verificación de códigos aún no está implementada, por lo que se rechaza siempre** (no se emiten tokens). `400` datos inválidos.

### `GET /api/v1/auth/me` (requiere token)

Devuelve el `UserDto` del usuario autenticado. `401` sin token; `404` si el usuario ya no existe.

### `GET /api/v1/auth/{id}` (rol `Administrator` o `SuperAdmin`)

Devuelve un usuario por id. `403` para otros roles; `404` si no existe.

`UserDto`: `id`, `firstName`, `lastName`, `fullName`, `email`, `documentNumber`, `documentType`, `status`, `emailVerified`, `twoFactorEnabled`, `roles`, `lastLoginAt`, `createdAt`.

**No implementado:** refresco de tokens, logout, recuperación y cambio de contraseña, habilitar 2FA.

## Medical Appointments — `/api/v1/appointments`

Todos los endpoints de turnos requieren token. La identidad del paciente **se toma siempre del token**, nunca del cuerpo ni de la ruta. Un turno solo lo puede consultar o modificar su paciente titular o un usuario `Administrator`/`SuperAdmin`.

### Reglas de reserva

Al reservar o reprogramar, el servidor comprueba, en este orden, y responde `400` con el motivo (o `409` si hay conflicto):

1. El médico y el centro de salud están activos.
2. El médico está asignado a ese centro y atiende la especialidad (principal o secundaria); si el centro declara especialidades, debe ofrecerla.
3. El turno es **futuro** (fecha y hora, según la zona horaria del centro: `Booking:TimeZoneId`, por defecto `America/Argentina/Cordoba`) y dentro de los próximos **90 días**.
4. El horario cae dentro de un **horario de atención activo** del médico en ese centro para ese día de la semana, y empieza en una **franja** válida: inicio del horario + k × la duración estándar del turno del médico (por ejemplo, 08:00, 08:30, 09:00… con 30 minutos).
5. El médico no tiene otro turno que se superponga (`409`).
6. El paciente no tiene otro turno superpuesto con cualquier médico (`409`).

### `GET /api/v1/doctors?specialty=&healthCenterId=` (requiere token)

Lista los médicos **activos**, opcionalmente por especialidad (número del enum) y centro. Cada médico: `id`, `firstName`, `lastName`, `fullName`, `licenseNumber`, `primarySpecialty`, `secondarySpecialties`, `email`, `phoneNumber`, `defaultAppointmentDuration`, `isActive`, `healthCenterIds`.

### `GET /api/v1/appointments/available-slots?doctorId=&healthCenterId=&date=&specialty=` (requiere token)

Franjas libres de un médico en un centro un día (`date` = `YYYY-MM-DD`): su horario cortado en franjas de la duración estándar del médico, sin las que ya tienen un turno no cancelado y sin las que ya pasaron. Respuesta: lista de `{ date, startTime, endTime, doctorId, doctorName, healthCenterId, healthCenterName }`.

- Lista vacía si el día no tiene horario, el médico o el centro están inactivos, el médico no atiende en ese centro, la fecha es pasada o está a más de 90 días.
- `404` si el médico o el centro no existen.

### `POST /api/v1/appointments`

```json
{
  "patientName": "Juan Pérez",
  "patientDocumentNumber": "12345678",
  "patientPhoneNumber": null,
  "patientEmail": "juan.perez@example.com",
  "doctorId": "00000000-0000-0000-0000-000000000000",
  "healthCenterId": "00000000-0000-0000-0000-000000000000",
  "specialty": 0,
  "scheduledDate": "2026-12-15T00:00:00",
  "startTime": "10:00:00",
  "durationMinutes": null,
  "attentionType": 0,
  "reason": "Consulta general"
}
```

- `patientId` es opcional y **se ignora**, salvo para `Administrator`/`SuperAdmin`, que pueden crear turnos a nombre de otro paciente.
- `specialty`: entero del enum `MedicalSpecialty` (`0` GeneralMedicine, `1` Pediatrics, `2` Cardiology, `3` Dermatology, …; ver `MedicalEnums.cs`).
- `attentionType`: `0` InPerson, `1` Telemedicine, `2` HomeVisit. `durationMinutes` omitido usa la duración por defecto del médico.
- Los datos se validan antes del handler (nombre y documento obligatorios con los largos máximos de la base, email con formato válido, médico y centro no vacíos, enums definidos, fecha no pasada, duración entre 1 y 480 minutos, motivo de hasta 1000 caracteres) y luego se aplican las **reglas de reserva**. Un fallo responde `400` con `{ "message": "..." }`.
- Respuestas: `201` con el turno (`AppointmentDto`), `400` datos o reglas, `409` horario del médico o del paciente ocupado.

### `GET /api/v1/appointments/{id}`

`200` con el turno. `404` si no existe **o si pertenece a otro paciente** (no se revela su existencia).

### `GET /api/v1/appointments/patient/me?upcomingOnly=false`

Turnos del usuario autenticado. `200`.

### `GET /api/v1/appointments/patient/{patientId}?upcomingOnly=false`

Turnos del paciente indicado. `200`; `403` si `patientId` no es el del usuario autenticado y este no es administrador.

### `POST /api/v1/appointments/{id}/reschedule`

Cuerpo: `{ "newDate": "2026-12-22T00:00:00", "newStartTime": "11:00:00" }`. Lo hace el paciente titular o un administrador. El nuevo horario cumple las mismas **reglas de reserva**; el turno queda en estado `Rescheduled` y debe volver a confirmarse. Respuestas: `200` con el turno, `400` (mismo horario que el actual, reglas, o estado que no lo permite: completado, en atención, cancelado o ausente), `404` (no existe o es ajeno), `409` (horario ocupado). Publica `AppointmentRescheduled`.

### `POST /api/v1/appointments/{id}/confirm`

Confirma un turno `Scheduled` o `Rescheduled`. `200` `{ "message": "..." }`; `400` si el estado no lo permite; `404` si no existe o es ajeno.

### `POST /api/v1/appointments/{id}/cancel`

Cuerpo: `{ "reason": "Motivo de la cancelación" }` (obligatorio, hasta 500 caracteres). `200` `{ "message": "..." }`; `400` si el turno no puede cancelarse; `404` si no existe o es ajeno.

`AppointmentDto`: `id`, `patientId`, `patientName`, `patientDocumentNumber`, `patientPhoneNumber`, `patientEmail`, `doctorId`, `doctorName`, `specialty`, `healthCenterId`, `healthCenterName`, `scheduledDate`, `startTime` (`HH:mm`), `endTime`, `durationMinutes`, `status`, `attentionType`, `reason`, `notes`, `cancellationReason`, `createdAt`, `confirmedAt`, `cancelledAt`, `completedAt`. `status` es uno de `Scheduled`, `Confirmed`, `InProgress`, `Completed`, `Cancelled`, `NoShow`, `Rescheduled`.

Ciclo de vida: `Scheduled` → `Confirmed` → `InProgress` → `Completed`; `Rescheduled` vuelve a pedir confirmación; `Cancelled` y `NoShow` son finales.

### `GET /api/v1/healthcenters?city=&specialty=` (anónimo)

Lista centros de salud **activos** (`id`, `name`, `code`, `address`, `city`, `province`, `phoneNumber`, `email`, `latitude`, `longitude`, `isActive`, `specialties`).

## Administración de turnos — `/api/v1/admin/appointments`

El área de administración del tema «turnos». Roles y política general: [ADMIN.md](ADMIN.md). Sin token `401`; con un rol insuficiente `403` (la comprobación se hace en la API y otra vez en la capa de aplicación).

### Personal (`HealthWorker`, `Administrator`, `SuperAdmin`)

| Método y ruta | Descripción |
|---|---|
| `GET /admin/appointments?from=&to=&doctorId=&healthCenterId=&patientId=&status=&page=1&pageSize=20` | Busca turnos de cualquier paciente. `from`/`to` son fechas `YYYY-MM-DD` (`to` no puede ser anterior a `from`); `status` es el nombre del estado. Respuesta paginada: `{ items, totalCount, pageNumber, pageSize, totalPages, hasPreviousPage, hasNextPage }`, ordenada por fecha y hora (`pageSize` máx. 100). |
| `POST /admin/appointments/{id}/complete` | Completa la atención. Cuerpo opcional `{ "notes": "..." }` (hasta 2000). Solo desde el día del turno en adelante; si no estaba «en atención» la inicia. Publica `AppointmentCompleted`. |
| `POST /admin/appointments/{id}/no-show` | Marca que el paciente no se presentó. Solo cuando ya pasó la hora del turno. Publica `AppointmentNoShow`. |

`complete` y `no-show`: `200` `{ "message": "..." }`, `400` (todavía no es el día/la hora, o el estado no lo permite), `403`, `404`.

### Auditoría (`Administrator`, `SuperAdmin`)

| Método y ruta | Descripción |
|---|---|
| `GET /admin/appointments/audit?userId=&action=&resourceType=&resourceId=&outcome=&from=&to=&page=1&pageSize=50` | Consulta el registro de auditoría, del más reciente al más antiguo (`pageSize` máx. 200). `outcome`: `Success`, `Failure` o `Denied`. Cada entrada trae `occurredAtUtc`, `userId`, `roles`, `action`, `resourceType`, `resourceId`, `outcome`, `reason`, `details`, `remoteIp` y `traceId`. La propia consulta queda registrada (`ViewAuditLog`). |

Qué se registra y cómo está protegido: [AUDITING.md](AUDITING.md).

### Catálogo (`Administrator`, `SuperAdmin`)

**Centros de salud** — `/admin/appointments/health-centers`

| Método y ruta | Descripción |
|---|---|
| `GET /` | Todos los centros, incluidos los inactivos. |
| `GET /{id}` | Un centro (`404` si no existe). |
| `POST /` | Crea un centro. `{ name, code, address, city, province, phoneNumber?, email?, latitude?, longitude?, specialties? }`. `code` es único (`409`), solo letras, números, `.`, `-`, `_`. Latitud y longitud se informan juntas. `201`. |
| `PUT /{id}` | Actualiza los datos (el `code` no cambia). |
| `POST /{id}/activate`, `POST /{id}/deactivate` | `204`. Un centro inactivo no admite reservas ni aparece en `GET /healthcenters`. |
| `PUT /{id}/specialties/{specialty}`, `DELETE /{id}/specialties/{specialty}` | Agrega o quita una especialidad (idempotente). |

**Médicos** — `/admin/appointments/doctors`

| Método y ruta | Descripción |
|---|---|
| `GET /?specialty=&healthCenterId=&includeInactive=true` | Lista los médicos (sin horarios). |
| `GET /{id}` | Un médico con `healthCenterIds` y `schedules`. |
| `POST /` | Da de alta un médico. `{ firstName, lastName, licenseNumber, primarySpecialty, email?, phoneNumber?, defaultAppointmentDuration? (5–120), healthCenterIds? }`. La matrícula es única (`409`); un centro inexistente es `404`. `201`. |
| `PUT /{id}` | Actualiza nombre, matrícula, especialidad principal, contacto y duración estándar del turno (5–120 min). Cambiar la duración cambia la grilla de franjas. |
| `POST /{id}/activate`, `POST /{id}/deactivate` | `204`. Un médico inactivo no admite reservas, no figura en `GET /doctors` y no ofrece franjas. |
| `PUT /{id}/health-centers/{healthCenterId}` | Asigna el médico a un centro. |
| `DELETE /{id}/health-centers/{healthCenterId}` | Lo quita del centro y elimina sus horarios allí. `409` si tiene turnos pendientes en ese centro. |
| `PUT /{id}/specialties/{specialty}`, `DELETE /{id}/specialties/{specialty}` | Agrega o quita una especialidad secundaria. |

**Horarios de atención** — `/admin/appointments/doctors/{id}/schedules`

| Método y ruta | Descripción |
|---|---|
| `POST /` | Agrega un horario. `{ healthCenterId, dayOfWeek, startTime, endTime, maxAppointmentsPerSlot? }`. El médico debe estar asignado al centro y el horario debe durar al menos una franja; no puede superponerse con otro del mismo día y centro (`409`; contiguos sí). `201`. |
| `DELETE /{scheduleId}` | Elimina el horario. `409` si hay turnos pendientes ese día de la semana en ese centro. `204`. |
| `POST /{scheduleId}/activate`, `POST /{scheduleId}/deactivate` | Activa o desactiva (desactivar tiene la misma restricción; activar no puede dejar horarios superpuestos). `204`. |

Errores de negocio de la administración: `400` (datos inválidos o regla), `404` (centro, médico u horario inexistente), `409` (`HealthCenter.CodeExists`, `Doctor.LicenseExists`, `Schedule.Overlap`, `Doctor.HasUpcomingAppointments`).

### Datos de demostración

Con `Seed__DemoData=true` (lo activa el compose) existen 2 centros, 4 médicos con horarios, y dos cuentas de personal, `admin.demo@example.com` (`Administrator`) y `staff.demo@example.com` (`HealthWorker`), cuya contraseña es la `DEMO_USERS_PASSWORD` del `.env`. Detalle en [DEVELOPMENT.md](DEVELOPMENT.md#datos-de-demostración).

## Notifications — `/api/v1/notifications`

Todos los endpoints requieren token y operan sobre el usuario autenticado. Las notificaciones de turnos se crean solas al recibir los eventos de Medical Appointments (ver [Eventos](#eventos-de-integración)).

| Método y ruta | Descripción | Respuestas |
|---|---|---|
| `GET /api/v1/notifications?unreadOnly=false&page=1&pageSize=20` | Notificaciones del usuario | `200` |
| `GET /api/v1/notifications/unread-count` | Cantidad de no leídas | `200` |
| `POST /api/v1/notifications/{id}/read` | Marca una como leída | `204`, `403`, `404` |
| `POST /api/v1/notifications/read-all` | Marca todas como leídas | `204` |

El envío por email, SMS y push es un stub; hoy no se envía nada externo.

## Eventos de integración

Medical Appointments publica un evento en Redis Streams (stream `events:appointments`) cuando un turno cambia de estado; Notifications los consume y crea una notificación in-app para el paciente. No son endpoints HTTP, pero son un contrato público entre servicios:

| Evento | Se publica al | Notificación resultante |
|---|---|---|
| `AppointmentCreatedIntegrationEvent` | `POST /appointments` (201) | «Turno agendado» |
| `AppointmentConfirmedIntegrationEvent` | `POST /appointments/{id}/confirm` (200) | «Turno confirmado» |
| `AppointmentCancelledIntegrationEvent` | `POST /appointments/{id}/cancel` (200), incluye `reason` | «Turno cancelado» (prioridad alta) |
| `AppointmentRescheduledIntegrationEvent` | `POST /appointments/{id}/reschedule` (200), incluye el horario anterior | «Turno reprogramado» (prioridad alta) |
| `AppointmentCompletedIntegrationEvent` | `POST /admin/appointments/{id}/complete` (200) | «Atención finalizada» |
| `AppointmentNoShowIntegrationEvent` | `POST /admin/appointments/{id}/no-show` (200) | «Ausencia registrada» (prioridad alta) |

Las peticiones rechazadas (400, 403, 404, 409) no publican nada. La publicación es de mejor esfuerzo: si Redis falla, la operación HTTP igual responde bien y el evento se pierde (queda en el log). Formato, garantías y operación: [EVENTS.md](EVENTS.md).

## Ejemplo con cURL

```bash
# 1. Iniciar sesión y guardar el token (requiere jq)
TOKEN=$(curl -s -X POST http://localhost:5001/api/v1/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"juan.perez@example.com","password":"<contraseña>"}' | jq -r .accessToken)

# 2. Consultar un turno propio
curl -H "Authorization: Bearer $TOKEN" http://localhost:5002/api/v1/appointments/<id-del-turno>
```
