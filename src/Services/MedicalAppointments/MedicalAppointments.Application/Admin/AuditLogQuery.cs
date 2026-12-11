using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Behaviors;

namespace MedicalAppointments.Application.Admin;

/// <summary>Una línea del registro de auditoría tal como se devuelve por la API.</summary>
public record AuditEntryDto(
    Guid Id,
    DateTime OccurredAtUtc,
    Guid? UserId,
    string Roles,
    string Action,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    string? Reason,
    string? Details,
    string? RemoteIp,
    string? TraceId);

/// <summary>
/// Consulta el registro de auditoría del servicio (solo administradores). La propia consulta queda registrada:
/// quién revisó el historial también es información sensible.
/// </summary>
public record GetAuditLogQuery(
    Guid? UserId,
    string? Action,
    string? ResourceType,
    string? ResourceId,
    AuditOutcome? Outcome,
    DateTime? From,
    DateTime? To,
    int Page = 1,
    int PageSize = 50) : IQuery<PagedResult<AuditEntryDto>>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "ViewAuditLog";
    public string AuditResourceType => "AuditLog";
    public string? AuditDetails => $"userId={UserId};action={Action};resourceType={ResourceType};resourceId={ResourceId};outcome={Outcome};page={Page}";
}

public class GetAuditLogQueryHandler : IQueryHandler<GetAuditLogQuery, PagedResult<AuditEntryDto>>
{
    public const int MaxPageSize = 200;

    private readonly IAuditReader _reader;

    public GetAuditLogQueryHandler(IAuditReader reader) => _reader = reader;

    public async Task<Result<PagedResult<AuditEntryDto>>> Handle(GetAuditLogQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(request.Page, 1);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        var criteria = new AuditSearchCriteria(
            request.UserId, request.Action, request.ResourceType, request.ResourceId, request.Outcome,
            request.From?.ToUniversalTime(), request.To?.ToUniversalTime());

        var (items, total) = await _reader.SearchAsync(criteria, page, pageSize, cancellationToken);

        var dtos = items.Select(e => new AuditEntryDto(
            e.Id, DateTime.SpecifyKind(e.OccurredAtUtc, DateTimeKind.Utc), e.UserId, e.Roles, e.Action, e.ResourceType,
            e.ResourceId, e.Outcome.ToString(), e.Reason, e.Details, e.RemoteIp, e.TraceId)).ToList();

        return Result.Success(new PagedResult<AuditEntryDto>(dtos, total, page, pageSize));
    }
}
