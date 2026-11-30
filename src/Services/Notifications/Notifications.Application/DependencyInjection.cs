using CityServicesHub.BuildingBlocks.EventBus;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Application.Behaviors;
using Notifications.Application.Events;
using System.Reflection;

namespace Notifications.Application;

/// <summary>
/// Registro de servicios de la capa Application.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
        });

        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

        // Manejadores de eventos de otros servicios (los invoca el consumidor del bus de eventos)
        services.AddEventHandler<AppointmentCreatedIntegrationEvent, AppointmentCreatedNotificationHandler>();
        services.AddEventHandler<AppointmentConfirmedIntegrationEvent, AppointmentConfirmedNotificationHandler>();
        services.AddEventHandler<AppointmentCancelledIntegrationEvent, AppointmentCancelledNotificationHandler>();
        services.AddEventHandler<AppointmentRescheduledIntegrationEvent, AppointmentRescheduledNotificationHandler>();
        services.AddEventHandler<AppointmentCompletedIntegrationEvent, AppointmentCompletedNotificationHandler>();
        services.AddEventHandler<AppointmentNoShowIntegrationEvent, AppointmentNoShowNotificationHandler>();

        return services;
    }
}
