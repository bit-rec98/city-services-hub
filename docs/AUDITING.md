# Auditoría de accesos

Cómo se registra quién hizo qué sobre qué datos, y cómo reutilizarlo en otro servicio. La decisión está en [ADR-004](architecture/decisions/ADR-004-access-auditing.md).

**Audiencia:** quien revisa el historial, y quien agregue auditoría a un servicio o a una operación nueva.

## 1. Qué se registra

Cada línea (`AuditEntry`) guarda: cuándo (UTC), quién (`userId` y sus roles en ese momento), qué (`action`), sobre qué (`resourceType` y `resourceId`), el resultado (`Success`, `Failure` o `Denied`), el código de error si no se realizó, parámetros relevantes (`details`), la IP y el `traceId` de la petición (sirve para cruzarlo con los registros de la aplicación).

**Nunca** se guardan contraseñas, tokens ni datos personales del paciente (nombre, documento, motivo de la consulta): solo identificadores y filtros.

| Qué | Cómo se registra | Servicio |
|---|---|---|
| Altas, cambios, activaciones y bajas de centros, médicos, especialidades y horarios | Automático (el comando lleva la marca `IAuditedRequest`) | Medical Appointments |
| Búsqueda de turnos, completar atención, marcar ausencia | Automático | Medical Appointments |
| Consulta del propio registro de auditoría (`ViewAuditLog`) | Automático | Medical Appointments |
| Un administrador lee un turno ajeno o lista los turnos de otra persona (`ViewAppointment`, `ListPatientAppointments`) | Explícito en el handler: solo cuando el dato es de otro; el paciente leyendo lo suyo no deja rastro | Medical Appointments |
| Un ciudadano intenta listar los turnos de otro (`Denied`) | Explícito en el handler | Medical Appointments |
| Una política de autorización deniega a un usuario autenticado (`AccessDenied`, `403`) | Automático, para toda la API del servicio | Medical Appointments |

No se registran los `401` (no hay usuario a quien atribuirlos y serían ruido) ni lo que hace el ciudadano con sus propios turnos (reservar, confirmar, cancelar): eso ya queda en los eventos de integración y en el propio turno.

## 2. Garantías y límites

- **Falla de forma segura:** si no se puede escribir el registro, la operación falla; no se completa sin dejar rastro.
- **Solo agregar:** un disparador de PostgreSQL rechaza `UPDATE` y `DELETE` sobre la tabla `AuditEntries`, y el código no tiene operaciones de modificación. Protege contra errores y abusos desde la aplicación. **No protege** contra quien sea dueño de la base (puede quitar el disparador): para eso hay que enviar el registro a un sistema externo de solo escritura (no implementado).
- **Misma transacción no:** el registro se guarda aparte de la operación. Si la operación se confirma y el registro falla, la operación ya está hecha y la API responde con error. Es el compromiso aceptado hasta tener un *outbox*.
- **Sin retención ni borrado definidos.** La tabla crece sin límite; definir un plazo de conservación (y cómo archivarlo sin romper el «solo agregar») es una decisión pendiente.
- **La IP registrada es la del proxy** (hoy, la del contenedor de Nginx o del gateway): los servicios no leen `X-Forwarded-For`, así que `remoteIp` no identifica al cliente real detrás de ellos. Se corrige junto con el límite de intentos del gateway, que también necesita la IP real.
- Lo que se registra de una persona es información personal: acceso restringido a `Administrator` y `SuperAdmin`.

## 3. Consultar el registro

`GET /api/v1/admin/appointments/audit` con filtros por usuario, acción, recurso, resultado y fechas. Ver [API.md](API.md#auditoría-administrator-superadmin). Ejemplos de preguntas que responde:

- ¿Quién consultó los turnos de este paciente? → `?resourceType=Patient&resourceId=<id>` o `?action=ViewAppointment`.
- ¿Qué intentó hacer sin permiso este usuario? → `?userId=<id>&outcome=Denied`.
- ¿Quién modificó este médico? → `?resourceType=Doctor&resourceId=<id>`.

## 4. Reutilizarlo en un servicio

La auditoría es un bloque común en `src/BuildingBlocks`: `Auditing` (contratos y comportamiento de MediatR, sin dependencia de base de datos) y `Auditing.Infrastructure` (almacén con EF Core y PostgreSQL). Cada servicio guarda el registro **en su propia base**.

1. **Referencias.** La capa Application referencia `Auditing`; Infrastructure, `Auditing.Infrastructure`. Añade las dos líneas `COPY` del `.csproj` en el Dockerfile del servicio.
2. **Modelo.** En `OnModelCreating` del DbContext: `modelBuilder.ApplyAuditing();`.
3. **Migración.** Crea la migración y agrega a `Up` `migrationBuilder.AddAppendOnlyAuditTrigger();` (y `DropAppendOnlyAuditTrigger()` a `Down`, antes de borrar la tabla).
4. **Registro.** En Infrastructure: `services.AddAuditing<TuDbContext>();`. En Application, **antes** que los demás comportamientos: `services.AddAuditBehavior();` (debe ser el más externo para registrar también los accesos denegados y los fallos de validación).
5. **Marcar operaciones.** Haz que el comando o la consulta implemente `IAuditedRequest` (`AuditAction`, `AuditResourceType` y, opcionalmente, `AuditResourceId` y `AuditDetails`). Para auditar solo ciertos casos, inyecta `IAuditLog` en el handler y llama a `RecordAsync`.
6. **Consulta.** Si el servicio expone el historial, usa `IAuditReader` detrás de una política de administrador.
7. **Pruebas.** Comprueba el registro de un éxito, un fallo y un acceso denegado, y que `UPDATE`/`DELETE` sean rechazados (ver `AppointmentsApiTests.Audit.cs`).

Guía para decidir qué auditar: toda **lectura de datos personales o de salud de otra persona**, toda **operación de administración** y todo **acceso denegado** a algo protegido.

## 5. Pendiente

- Identity y Notifications todavía no usan el bloque (por ejemplo, `GET /auth/{id}`, que un administrador usa para ver a otro usuario, aún no deja rastro).
- Retención, archivo y envío a un almacén externo de solo escritura.
- Pantalla de consulta en el frontend.
