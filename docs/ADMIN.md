# Administración por tema: roles y alcance

Cómo está organizada la administración del sistema y qué puede hacer cada rol. La decisión de diseño está en [ADR-003](architecture/decisions/ADR-003-admin-areas-and-roles.md). Hoy **solo existe el área de administración del tema «turnos»**; los demás temas están definidos como propuesta y no tienen código.

**Audiencia:** quien administra el sistema, y quien agregue el área de administración de un tema nuevo.

## 1. Convenciones

- **Una área de administración por tema**, bajo `/api/v1/admin/<tema>/...` (por ejemplo `/api/v1/admin/appointments`). El gateway enruta cada área al servicio dueño del tema.
- **Un rol (o conjunto de roles) por área**, definido como *política de autorización* en el servicio. Los roles viven en Identity (`UserRole`) y llegan en el token.
- **Lo que no es administración** (lo que hace el ciudadano con sus propios datos) queda en las rutas normales (`/api/v1/appointments`, …) y se autoriza por **propiedad del recurso**, no por rol.
- **Defensa en profundidad:** el rol se comprueba en la API (política del controlador) **y otra vez** en la capa de aplicación (un comportamiento de MediatR con los marcadores `IAdministratorRequest` e `IStaffRequest`), de modo que un handler invocado desde otro lugar sigue protegido.
- Los errores no revelan existencia: sin token `401`, rol insuficiente `403`.

## 2. Roles

| Rol (`UserRole`) | Quién es | Estado |
|---|---|---|
| `Citizen` | Ciudadano. Se asigna al registrarse. | Implementado |
| `HealthWorker` | Trabajador de salud. | **Con permisos** en turnos (personal) |
| `Administrator` | Administrador del sistema. | **Con permisos** en turnos (todo) |
| `SuperAdmin` | Súper administrador. | **Con permisos** en turnos (igual que `Administrator`) |
| `MunicipalEmployee`, `TaxAgent`, `HRManager`, `LegislativeStaff` | Empleados y áreas municipales. | Existen como roles, **sin permisos todavía** (sus temas no están implementados) |

Los roles se guardan en la base de Identity. **No hay todavía una API para asignar roles**: las cuentas con rol de personal se crean con los datos de demostración (`admin.demo@example.com`, `staff.demo@example.com`) o directamente en la base. Es una limitación conocida.

## 3. Tema «turnos» (implementado)

Políticas: `AppointmentsAdmin` (`Administrator`, `SuperAdmin`) y `AppointmentsStaff` (esos dos y `HealthWorker`).

| Acción | `Citizen` | `HealthWorker` | `Administrator` / `SuperAdmin` |
|---|---|---|---|
| Reservar, ver, confirmar, cancelar y reprogramar **sus** turnos | Sí | Sí (como cualquier paciente) | Sí |
| Ver, cancelar o reprogramar turnos **de otros** | No (`404`) | No (`404`) | Sí |
| Crear un turno a nombre de otro paciente | No | No | Sí |
| Buscar turnos de cualquier paciente | No (`403`) | Sí | Sí |
| Completar la atención / marcar ausencia | No (`403`) | Sí | Sí |
| Crear, editar, activar y desactivar centros de salud | No | No (`403`) | Sí |
| Crear, editar, activar y desactivar médicos; asignarlos a centros; especialidades | No | No (`403`) | Sí |
| Crear, desactivar y eliminar horarios de atención | No | No (`403`) | Sí |
| Consultar el registro de auditoría | No (`403`) | No (`403`) | Sí |

Todo lo que hace el personal y todo acceso denegado queda en el [registro de auditoría](AUDITING.md). Las rutas están en [API.md](API.md#administración-de-turnos--apiv1adminappointments). Reglas de negocio que protegen al sistema: ver más abajo.

### Reglas de negocio de la administración

- Un **centro o médico inactivo** deja de admitir reservas nuevas y de aparecer en los listados públicos; los turnos ya existentes no se tocan (se pueden cancelar o reprogramar).
- **No se puede** quitar a un médico de un centro, ni eliminar o desactivar un horario, mientras haya turnos pendientes (no cancelados, completados ni ausentes) en ese centro, o ese día de la semana para un horario. Primero hay que cancelarlos o reprogramarlos.
- Un horario debe durar al menos una franja y no puede superponerse con otro del mismo médico, centro y día.
- Códigos de centro y matrículas de médico son únicos.
- Completar solo desde el día del turno; marcar ausencia solo cuando ya pasó la hora.

## 4. Otros temas (propuesta, sin implementar)

Esta tabla es una **propuesta de reparto**, no una decisión tomada ni código existente. Cuando se construya cada tema se confirma el rol y se registra en un ADR.

| Tema | Área de administración | Rol propuesto | Qué administraría (a definir) |
|---|---|---|---|
| Economía / Impuestos | `/api/v1/admin/tax` | `TaxAgent` + `Administrator` | Tipos de impuesto, deudas, pagos, comprobantes |
| Gestión / RR. HH. | `/api/v1/admin/hr` | `HRManager` + `Administrator` | Empleados, licencias, evaluaciones |
| Legislativo | `/api/v1/admin/legislative` | `LegislativeStaff` + `Administrator` | Expedientes, ordenanzas, aprobaciones |
| Identidad (transversal) | `/api/v1/admin/identity` | `Administrator` / `SuperAdmin` | Usuarios, asignación de roles, bloqueo y desbloqueo de cuentas |

La administración de **Identidad** es la que hace falta primero: permitiría asignar roles sin tocar la base.

## 5. Cómo agregar el área de administración de un tema

1. **Rol y política.** Elige el rol (de `UserRole`) y define la política en el `Program.cs` del servicio: `AddAuthorizationBuilder().AddPolicy("<Tema>Admin", p => p.RequireRole(...))`.
2. **Ruta.** Los controladores van en `api/v1/admin/<tema>/...`, con `[Authorize(Policy = ...)]`. Añade la ruta al gateway (`/api/v1/admin/<tema>/{**catch-all}` hacia el clúster del servicio).
3. **Defensa en profundidad.** Marca los comandos y consultas con `IAdministratorRequest` o `IStaffRequest` (o define marcadores nuevos para el rol del tema) y registra el comportamiento de autorización del servicio.
4. **Reglas.** Valida la entrada con FluentValidation, devuelve `Result` con códigos de error (`<Entidad>.NotFound` se traduce a `404`, los de conflicto a `409`; ver `ApiResultExtensions`) y protege las operaciones que dejarían datos huérfanos.
5. **Pruebas.** Cubre sin token (`401`), cada rol (`403`/`200`), validación, conflictos y un recorrido completo, con pruebas de integración.
6. **Documenta** la tabla de permisos de este archivo y las rutas de [API.md](API.md).
