using System.Security.Claims;
using CityServicesHub.BuildingBlocks.Common.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CityServicesHub.BuildingBlocks.Security;

/// <summary>
/// Expone la identidad del usuario autenticado de la petición HTTP actual. La identidad proviene
/// únicamente del token ya validado; nunca de datos enviados por el cliente en el cuerpo o la ruta.
/// </summary>
public class HttpContextCurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextCurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? Principal => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    /// <summary>La identidad autenticada, o <c>null</c> si no hay petición o el usuario es anónimo.</summary>
    private ClaimsPrincipal? Authenticated => Principal is { Identity.IsAuthenticated: true } principal ? principal : null;

    public string? UserId =>
        Authenticated?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Authenticated?.FindFirstValue("sub");

    public string? UserName => Authenticated?.Identity?.Name;

    public string? Email =>
        Authenticated?.FindFirstValue(ClaimTypes.Email) ?? Authenticated?.FindFirstValue("email");

    public IEnumerable<string> Roles =>
        Authenticated is { } principal
            ? principal.FindAll(ClaimTypes.Role).Concat(principal.FindAll("role")).Select(c => c.Value).Distinct()
            : Enumerable.Empty<string>();

    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);

    public bool HasClaim(string claimType, string claimValue) =>
        IsAuthenticated && Principal!.HasClaim(claimType, claimValue);
}

public static class CurrentUserExtensions
{
    /// <summary>Registra <see cref="ICurrentUserService"/> respaldado por el HttpContext.</summary>
    public static IServiceCollection AddCityServicesCurrentUser(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, HttpContextCurrentUserService>();
        return services;
    }
}
