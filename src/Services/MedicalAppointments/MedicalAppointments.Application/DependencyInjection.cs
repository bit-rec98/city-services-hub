using CityServicesHub.BuildingBlocks.Auditing;
using FluentValidation;
using MedicalAppointments.Application.Behaviors;
using MedicalAppointments.Application.Booking;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace MedicalAppointments.Application;

/// <summary>
/// Extensión para registrar servicios de la capa Application.
/// </summary>
public static class DependencyInjection
{
    /// <param name="timeZoneId">
    /// Zona horaria (id IANA o de Windows) de los turnos; por defecto la de Córdoba, Argentina.
    /// Se configura con <c>Booking:TimeZoneId</c>.
    /// </param>
    public static IServiceCollection AddMedicalAppointmentsApplication(
        this IServiceCollection services, string? timeZoneId = null)
    {
        // Reloj de la zona de los turnos (hora local del centro de salud)
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => new BookingClock(
            sp.GetRequiredService<TimeProvider>(), BookingClock.ResolveTimeZone(timeZoneId)));

        // MediatR
        services.AddMediatR(cfg => 
        {
            cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
        });

        // FluentValidation
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        // Auditoría: el más externo, para registrar también los accesos denegados y los fallos de validación
        services.AddAuditBehavior();
        // Después la autorización (rol) y la validación de la entrada
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

        return services;
    }
}
