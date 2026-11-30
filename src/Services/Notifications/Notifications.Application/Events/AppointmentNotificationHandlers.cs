using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using MediatR;
using Notifications.Application.Commands;
using Notifications.Application.Interfaces;
using Notifications.Domain.Entities;

namespace Notifications.Application.Events;

/// <summary>
/// Convierte un evento de turno en una notificación in-app para el paciente. Los eventos se
/// entregan al menos una vez, así que el manejador es idempotente: si ya existe la notificación de
/// ese tipo de evento para ese turno, no crea otra.
/// </summary>
public abstract class AppointmentNotificationHandler<TEvent> : IIntegrationEventHandler<TEvent>
    where TEvent : AppointmentIntegrationEvent
{
    public const string AppointmentReferenceType = "Appointment";

    private readonly ISender _sender;
    private readonly INotificationRepository _repository;

    protected AppointmentNotificationHandler(ISender sender, INotificationRepository repository)
    {
        _sender = sender;
        _repository = repository;
    }

    protected abstract (string Title, string Content, NotificationPriority Priority) Describe(TEvent @event);

    public async Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default)
    {
        // La clave de deduplicación es (turno, tipo de evento): cada tipo ocurre una vez por turno.
        var alreadyNotified = await _repository.ExistsForReferenceAsync(
            AppointmentReferenceType, @event.AppointmentId, @event.EventType, cancellationToken);

        if (alreadyNotified)
            return;

        var (title, content, priority) = Describe(@event);

        var result = await _sender.Send(
            new SendNotificationCommand(
                UserId: @event.PatientId,
                Title: title,
                Content: content,
                Type: NotificationType.Appointment,
                Channel: NotificationChannel.InApp,
                Priority: priority,
                TemplateId: @event.EventType,
                ReferenceType: AppointmentReferenceType,
                ReferenceId: @event.AppointmentId),
            cancellationToken);

        if (result.IsFailure)
        {
            // Que el consumidor lo reintente y, si persiste, lo mande al stream de fallidos.
            throw new InvalidOperationException(
                $"No se pudo crear la notificación del evento {@event.EventType} {@event.Id}: {result.Error.Message}");
        }
    }

    protected static string When(AppointmentIntegrationEvent @event) =>
        $"el {@event.ScheduledDate:dd/MM/yyyy} a las {@event.StartTime}";
}

public sealed class AppointmentCreatedNotificationHandler : AppointmentNotificationHandler<AppointmentCreatedIntegrationEvent>
{
    public AppointmentCreatedNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentCreatedIntegrationEvent e) => (
        "Turno agendado",
        $"Tu turno con {e.DoctorName} en {e.HealthCenterName} quedó agendado para {When(e)}.",
        NotificationPriority.Normal);
}

public sealed class AppointmentConfirmedNotificationHandler : AppointmentNotificationHandler<AppointmentConfirmedIntegrationEvent>
{
    public AppointmentConfirmedNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentConfirmedIntegrationEvent e) => (
        "Turno confirmado",
        $"Tu turno con {e.DoctorName} en {e.HealthCenterName} fue confirmado para {When(e)}.",
        NotificationPriority.Normal);
}

public sealed class AppointmentCancelledNotificationHandler : AppointmentNotificationHandler<AppointmentCancelledIntegrationEvent>
{
    public AppointmentCancelledNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentCancelledIntegrationEvent e) => (
        "Turno cancelado",
        $"Se canceló tu turno con {e.DoctorName} en {e.HealthCenterName} previsto para {When(e)}. Motivo: {e.Reason}.",
        NotificationPriority.High);
}
