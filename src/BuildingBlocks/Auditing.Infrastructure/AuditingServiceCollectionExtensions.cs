using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>Registro de la auditoría respaldada por EF Core.</summary>
public static class AuditingServiceCollectionExtensions
{
    /// <summary>
    /// Registra <see cref="IAuditLog"/> e <see cref="IAuditReader"/> sobre el DbContext del servicio (que debe
    /// llamar a <see cref="AuditModelExtensions.ApplyAuditing"/> en <c>OnModelCreating</c>) y hace que los accesos
    /// denegados por las políticas de autorización (403) queden registrados.
    /// </summary>
    public static IServiceCollection AddAuditing<TContext>(this IServiceCollection services) where TContext : DbContext
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<EfAuditStore<TContext>>();
        services.AddScoped<IAuditLog>(sp => sp.GetRequiredService<EfAuditStore<TContext>>());
        services.AddScoped<IAuditReader>(sp => sp.GetRequiredService<EfAuditStore<TContext>>());

        // Decora el resultado de la autorización: conserva el comportamiento por defecto y registra los 403.
        services.TryAddSingleton<AuthorizationMiddlewareResultHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuditedAuthorizationResultHandler>();

        return services;
    }
}

/// <summary>
/// Registra en la auditoría los accesos denegados por una política de autorización a un usuario ya
/// autenticado (403): son intentos de usar algo para lo que no tiene rol. Los 401 (sin sesión) no se registran,
/// porque sería ruido y no hay un usuario que atribuir.
/// </summary>
public sealed class AuditedAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    public const string AccessDeniedAction = "AccessDenied";
    public const string EndpointResourceType = "Endpoint";

    private readonly AuthorizationMiddlewareResultHandler _default;

    public AuditedAuthorizationResultHandler(AuthorizationMiddlewareResultHandler @default)
    {
        _default = @default;
    }

    public async Task HandleAsync(
        RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden && context.User.Identity?.IsAuthenticated == true)
        {
            var audit = context.RequestServices.GetRequiredService<IAuditLog>();
            await audit.RecordAsync(
                new AuditRecord(
                    AccessDeniedAction,
                    EndpointResourceType,
                    $"{context.Request.Method} {context.Request.Path}",
                    AuditOutcome.Denied,
                    "Authorization.Forbidden"),
                context.RequestAborted);
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
