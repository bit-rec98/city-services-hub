using CityServicesHub.BuildingBlocks.Common.Application;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using MediatR;
using Notifications.Application.Commands;
using Notifications.Application.DTOs;
using Notifications.Application.Events;
using Notifications.Application.Interfaces;
using Notifications.Domain.Entities;

namespace Notifications.Tests.Events;

/// <summary>
/// Verifica cómo se convierten los eventos de turnos en notificaciones y que el manejo sea idempotente.
/// </summary>
public class AppointmentNotificationHandlerTests
{
    private readonly Mock<ISender> _sender = new();
    private readonly Mock<INotificationRepository> _repository = new();

    private static readonly Guid AppointmentId = Guid.NewGuid();
    private static readonly Guid PatientId = Guid.NewGuid();

    public AppointmentNotificationHandlerTests()
    {
        _repository
            .Setup(r => r.ExistsForSourceEventAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _sender
            .Setup(s => s.Send(It.IsAny<SendNotificationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new NotificationDto()));
    }

    private static AppointmentCreatedIntegrationEvent Created() => new()
    {
        AppointmentId = AppointmentId,
        PatientId = PatientId,
        DoctorName = "Dra. García",
        HealthCenterName = "Centro 1",
        ScheduledDate = new DateTime(2026, 12, 15),
        StartTime = "10:30"
    };

    [Fact]
    public async Task Created_SendsAnInAppNotificationToThePatient()
    {
        var handler = new AppointmentCreatedNotificationHandler(_sender.Object, _repository.Object);
        var @event = Created();

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c =>
                c.UserId == PatientId &&
                c.Channel == NotificationChannel.InApp &&
                c.Type == NotificationType.Appointment &&
                c.ReferenceType == "Appointment" &&
                c.ReferenceId == AppointmentId &&
                c.TemplateId == nameof(AppointmentCreatedIntegrationEvent) &&
                c.SourceEventId == @event.Id &&
                c.Title == "Turno agendado" &&
                c.Content.Contains("Dra. García") &&
                c.Content.Contains("15/12/2026") &&
                c.Content.Contains("10:30")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Confirmed_SendsAConfirmationNotification()
    {
        var handler = new AppointmentConfirmedNotificationHandler(_sender.Object, _repository.Object);
        var @event = new AppointmentConfirmedIntegrationEvent
        {
            AppointmentId = AppointmentId, PatientId = PatientId, DoctorName = "Dr. Pérez",
            HealthCenterName = "Centro 2", ScheduledDate = new DateTime(2026, 12, 20), StartTime = "09:00"
        };

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c => c.Title == "Turno confirmado" && c.TemplateId == nameof(AppointmentConfirmedIntegrationEvent)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Cancelled_IsHighPriorityAndIncludesTheReason()
    {
        var handler = new AppointmentCancelledNotificationHandler(_sender.Object, _repository.Object);
        var @event = new AppointmentCancelledIntegrationEvent
        {
            AppointmentId = AppointmentId, PatientId = PatientId, DoctorName = "Dr. Pérez",
            HealthCenterName = "Centro 2", ScheduledDate = new DateTime(2026, 12, 20), StartTime = "09:00",
            Reason = "el médico no atiende ese día"
        };

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c =>
                c.Priority == NotificationPriority.High && c.Content.Contains("el médico no atiende ese día")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AlreadyNotified_DoesNotCreateADuplicate()
    {
        var @event = Created();
        _repository
            .Setup(r => r.ExistsForSourceEventAsync(@event.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var handler = new AppointmentCreatedNotificationHandler(_sender.Object, _repository.Object);

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(It.IsAny<SendNotificationCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Rescheduled_MentionsThePreviousAndTheNewTimeWithHighPriority()
    {
        var handler = new AppointmentRescheduledNotificationHandler(_sender.Object, _repository.Object);
        var @event = new AppointmentRescheduledIntegrationEvent
        {
            AppointmentId = AppointmentId, PatientId = PatientId, DoctorName = "Dr. Pérez", HealthCenterName = "Centro 2",
            ScheduledDate = new DateTime(2026, 12, 22), StartTime = "11:00",
            PreviousScheduledDate = new DateTime(2026, 12, 20), PreviousStartTime = "09:00"
        };

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c =>
                c.Title == "Turno reprogramado" && c.Priority == NotificationPriority.High &&
                c.Content.Contains("20/12/2026") && c.Content.Contains("09:00") &&
                c.Content.Contains("22/12/2026") && c.Content.Contains("11:00") &&
                c.TemplateId == nameof(AppointmentRescheduledIntegrationEvent)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Completed_SendsAnInformationalNotification()
    {
        var handler = new AppointmentCompletedNotificationHandler(_sender.Object, _repository.Object);
        var @event = new AppointmentCompletedIntegrationEvent
        {
            AppointmentId = AppointmentId, PatientId = PatientId, DoctorName = "Dr. Pérez", HealthCenterName = "Centro 2",
            ScheduledDate = new DateTime(2026, 12, 20), StartTime = "09:00"
        };

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c => c.Title == "Atención finalizada" && c.Priority == NotificationPriority.Normal),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NoShow_SendsAHighPriorityNotification()
    {
        var handler = new AppointmentNoShowNotificationHandler(_sender.Object, _repository.Object);
        var @event = new AppointmentNoShowIntegrationEvent
        {
            AppointmentId = AppointmentId, PatientId = PatientId, DoctorName = "Dr. Pérez", HealthCenterName = "Centro 2",
            ScheduledDate = new DateTime(2026, 12, 20), StartTime = "09:00"
        };

        await handler.HandleAsync(@event);

        _sender.Verify(s => s.Send(
            It.Is<SendNotificationCommand>(c => c.Title == "Ausencia registrada" && c.Priority == NotificationPriority.High),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WhenTheNotificationCannotBeCreated_TheHandlerFailsSoTheEventIsRetried()
    {
        _sender
            .Setup(s => s.Send(It.IsAny<SendNotificationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<NotificationDto>(new Error("Notification.Invalid", "inválida")));
        var handler = new AppointmentCreatedNotificationHandler(_sender.Object, _repository.Object);

        var act = () => handler.HandleAsync(Created());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*inválida*");
    }
}
