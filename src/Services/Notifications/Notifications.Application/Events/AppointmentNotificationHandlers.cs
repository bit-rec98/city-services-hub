using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using MediatR;
using Notifications.Application.Commands;
using Notifications.Application.Interfaces;
using Notifications.Domain.Entities;

namespace Notifications.Application.Events;

/// <summary>
/// Convierte un evento de turno en una notificación in-app para el paciente. Los eventos se
/// entregan al menos una vez, así que el manejador es idempotente: si ya existe una notificación
/// creada a partir de ese mismo evento (por su id), no crea otra. Hay una restricción única en la base
/// que lo garantiza también ante procesamientos simultáneos.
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
        if (await _repository.ExistsForSourceEventAsync(@event.Id, cancellationToken))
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
                ReferenceId: @event.AppointmentId,
                SourceEventId: @event.Id),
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

public sealed class AppointmentRescheduledNotificationHandler : AppointmentNotificationHandler<AppointmentRescheduledIntegrationEvent>
{
    public AppointmentRescheduledNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentRescheduledIntegrationEvent e) => (
        "Turno reprogramado",
        $"Tu turno con {e.DoctorName} en {e.HealthCenterName} se reprogramó del {e.PreviousScheduledDate:dd/MM/yyyy} a las {e.PreviousStartTime} " +
        $"para {When(e)}. Recordá confirmarlo.",
        NotificationPriority.High);
}

public sealed class AppointmentCompletedNotificationHandler : AppointmentNotificationHandler<AppointmentCompletedIntegrationEvent>
{
    public AppointmentCompletedNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentCompletedIntegrationEvent e) => (
        "Atención finalizada",
        $"Se registró la atención de tu turno con {e.DoctorName} en {e.HealthCenterName} del {e.ScheduledDate:dd/MM/yyyy}.",
        NotificationPriority.Normal);
}

public sealed class AppointmentNoShowNotificationHandler : AppointmentNotificationHandler<AppointmentNoShowIntegrationEvent>
{
    public AppointmentNoShowNotificationHandler(ISender sender, INotificationRepository repository)
        : base(sender, repository) { }

    protected override (string, string, NotificationPriority) Describe(AppointmentNoShowIntegrationEvent e) => (
        "Ausencia registrada",
        $"Se registró que no asististe a tu turno con {e.DoctorName} en {e.HealthCenterName} previsto para {When(e)}.",
        NotificationPriority.High);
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
