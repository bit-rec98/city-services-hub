using System.Security.Claims;
using CityServicesHub.BuildingBlocks.Common.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>
/// Guarda y consulta el registro de auditoría en la base del propio servicio (cada servicio audita
/// sus datos). Completa cada registro con el usuario, sus roles, la hora, la IP y el id de la petición.
/// </summary>
public sealed class EfAuditStore<TContext> : IAuditLog, IAuditReader where TContext : DbContext
{
    private readonly TContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly TimeProvider _timeProvider;

    public EfAuditStore(
        TContext db, ICurrentUserService currentUser, IHttpContextAccessor httpContextAccessor, TimeProvider timeProvider)
    {
        _db = db;
        _currentUser = currentUser;
        _httpContextAccessor = httpContextAccessor;
        _timeProvider = timeProvider;
    }

    public async Task RecordAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.IsAuthenticated && Guid.TryParse(_currentUser.UserId, out var id) ? id : (Guid?)null;
        var roles = string.Join(",", _currentUser.Roles.OrderBy(r => r, StringComparer.Ordinal));
        var http = _httpContextAccessor.HttpContext;

        var entry = AuditEntry.Create(
            _timeProvider.GetUtcNow().UtcDateTime,
            userId,
            roles,
            record,
            http?.Connection.RemoteIpAddress?.ToString(),
            http?.TraceIdentifier);

        _db.Set<AuditEntry>().Add(entry);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<AuditEntry> Items, int TotalCount)> SearchAsync(
        AuditSearchCriteria criteria, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = _db.Set<AuditEntry>().AsNoTracking().AsQueryable();

        if (criteria.UserId.HasValue)
            query = query.Where(e => e.UserId == criteria.UserId.Value);
        if (!string.IsNullOrWhiteSpace(criteria.Action))
            query = query.Where(e => e.Action == criteria.Action);
        if (!string.IsNullOrWhiteSpace(criteria.ResourceType))
            query = query.Where(e => e.ResourceType == criteria.ResourceType);
        if (!string.IsNullOrWhiteSpace(criteria.ResourceId))
            query = query.Where(e => e.ResourceId == criteria.ResourceId);
        if (criteria.Outcome.HasValue)
            query = query.Where(e => e.Outcome == criteria.Outcome.Value);
        if (criteria.FromUtc.HasValue)
            query = query.Where(e => e.OccurredAtUtc >= criteria.FromUtc.Value);
        if (criteria.ToUtc.HasValue)
            query = query.Where(e => e.OccurredAtUtc <= criteria.ToUtc.Value);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.OccurredAtUtc).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }
}
