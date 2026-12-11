namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>Resultado de la operación auditada.</summary>
public enum AuditOutcome
{
    /// <summary>La operación se realizó.</summary>
    Success = 0,

    /// <summary>La operación se intentó y falló (validación, no encontrado, conflicto…).</summary>
    Failure = 1,

    /// <summary>Se denegó el acceso: faltaba el rol o el recurso es de otro usuario.</summary>
    Denied = 2
}

/// <summary>
/// Una línea del registro de auditoría: quién hizo qué, sobre qué recurso, cuándo y con qué resultado.
/// Es de solo agregar: no tiene operaciones de modificación y, en PostgreSQL, un disparador impide
/// actualizar o borrar filas (ver <see cref="AuditMigrationExtensions"/>).
/// </summary>
public sealed class AuditEntry
{
    public const int MaxDetailsLength = 1000;

    private AuditEntry()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Momento en que ocurrió, en UTC.</summary>
    public DateTime OccurredAtUtc { get; private set; }

    /// <summary>Usuario que realizó la operación; <c>null</c> si no estaba autenticado.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>Roles del usuario en ese momento, separados por coma.</summary>
    public string Roles { get; private set; } = string.Empty;

    /// <summary>Qué se hizo, por ejemplo <c>SearchAppointments</c>.</summary>
    public string Action { get; private set; } = string.Empty;

    /// <summary>Tipo de recurso afectado, por ejemplo <c>Appointment</c>.</summary>
    public string ResourceType { get; private set; } = string.Empty;

    /// <summary>Identificador del recurso, si la operación apunta a uno.</summary>
    public string? ResourceId { get; private set; }

    public AuditOutcome Outcome { get; private set; }

    /// <summary>Código del error cuando la operación no se realizó (por ejemplo <c>Appointment.NotFound</c>).</summary>
    public string? Reason { get; private set; }

    /// <summary>Parámetros relevantes (filtros, ids). Nunca datos personales ni secretos.</summary>
    public string? Details { get; private set; }

    /// <summary>Dirección IP con la que llegó la petición (la del proxy si hay uno delante).</summary>
    public string? RemoteIp { get; private set; }

    /// <summary>Identificador de la petición, para cruzarlo con los registros de la aplicación.</summary>
    public string? TraceId { get; private set; }

    public static AuditEntry Create(
        DateTime occurredAtUtc, Guid? userId, string roles, AuditRecord record, string? remoteIp, string? traceId) => new()
    {
        Id = Guid.NewGuid(),
        OccurredAtUtc = occurredAtUtc,
        UserId = userId,
        Roles = roles,
        Action = record.Action,
        ResourceType = record.ResourceType,
        ResourceId = Truncate(record.ResourceId, 100),
        Outcome = record.Outcome,
        Reason = Truncate(record.Reason, 100),
        Details = Truncate(record.Details, MaxDetailsLength),
        RemoteIp = Truncate(remoteIp, 64),
        TraceId = Truncate(traceId, 100)
    };

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}

/// <summary>Lo que quien audita informa de una operación; el contexto (usuario, hora, IP) lo agrega el registro.</summary>
public sealed record AuditRecord(
    string Action,
    string ResourceType,
    string? ResourceId = null,
    AuditOutcome Outcome = AuditOutcome.Success,
    string? Reason = null,
    string? Details = null);
