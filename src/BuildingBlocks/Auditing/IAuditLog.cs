namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>
/// Registra operaciones sensibles. Si el registro falla, la excepción **se propaga**: la operación
/// no debe completarse sin dejar rastro (falla de forma segura).
/// </summary>
public interface IAuditLog
{
    Task RecordAsync(AuditRecord record, CancellationToken cancellationToken = default);
}

/// <summary>Filtros de consulta del registro de auditoría; los nulos no se aplican.</summary>
public sealed record AuditSearchCriteria(
    Guid? UserId = null,
    string? Action = null,
    string? ResourceType = null,
    string? ResourceId = null,
    AuditOutcome? Outcome = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

/// <summary>Consulta del registro de auditoría, de más reciente a más antiguo.</summary>
public interface IAuditReader
{
    Task<(IReadOnlyList<AuditEntry> Items, int TotalCount)> SearchAsync(
        AuditSearchCriteria criteria, int page, int pageSize, CancellationToken cancellationToken = default);
}
