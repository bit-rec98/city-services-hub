using CityServicesHub.BuildingBlocks.Common.Application;
using CityServicesHub.BuildingBlocks.Common.Interfaces;
using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Events;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Application.Security;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.Interfaces;

namespace MedicalAppointments.Application.Commands;

/// <summary>Errores propios del ciclo de vida de un turno (reprogramar, completar, ausencia).</summary>
public static class LifecycleErrors
{
    public static readonly Error SameTime = new("Booking.SameTime", "El nuevo horario es el mismo que el actual.");
    public static readonly Error NotDueYet = new("Appointment.NotDueYet", "Solo se puede completar un turno del día de hoy o de días anteriores.");
    public static readonly Error NotStartedYet = new("Appointment.NotStartedYet", "Solo se puede marcar la ausencia cuando ya pasó la hora del turno.");

    public static Error InvalidOperation(string message) => new("Appointment.InvalidOperation", message);
}

/// <summary>
/// Reprograma un turno: lo puede hacer su paciente o un administrador, y el nuevo horario debe cumplir
/// las mismas reglas que una reserva (horario del médico, franja, sin conflictos).
/// </summary>
public class RescheduleAppointmentCommandHandler : ICommandHandler<RescheduleAppointmentCommand, AppointmentDto>
{
    private readonly IAppointmentRepository _appointments;
    private readonly IDoctorRepository _doctors;
    private readonly IHealthCenterRepository _healthCenters;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;
    private readonly BookingClock _clock;

    public RescheduleAppointmentCommandHandler(
        IAppointmentRepository appointments,
        IDoctorRepository doctors,
        IHealthCenterRepository healthCenters,
        ICurrentUserService currentUser,
        IEventBus eventBus,
        BookingClock clock)
    {
        _appointments = appointments;
        _doctors = doctors;
        _healthCenters = healthCenters;
        _currentUser = currentUser;
        _eventBus = eventBus;
        _clock = clock;
    }

    public async Task<Result<AppointmentDto>> Handle(RescheduleAppointmentCommand request, CancellationToken cancellationToken)
    {
        var appointment = await _appointments.GetByIdAsync(request.AppointmentId, cancellationToken);
        if (appointment is null || !AppointmentAccess.CanAccess(appointment, _currentUser))
            return Result.Failure<AppointmentDto>(AppointmentAccess.AppointmentNotFound);

        if (request.NewDate.Date == appointment.ScheduledDate.Date && request.NewStartTime == appointment.StartTime)
            return Result.Failure<AppointmentDto>(LifecycleErrors.SameTime);

        var doctor = await _doctors.GetByIdAsync(appointment.DoctorId, cancellationToken);
        var center = await _healthCenters.GetByIdAsync(appointment.HealthCenterId, cancellationToken);
        if (doctor is null || center is null)
            return Result.Failure<AppointmentDto>(new Error("Appointment.CatalogMissing", "El médico o el centro de salud del turno ya no existen."));

        var violation = BookingRules.Validate(
            doctor, center, appointment.Specialty, request.NewDate, request.NewStartTime,
            appointment.DurationMinutes, _clock.LocalNow);
        if (violation is not null)
            return Result.Failure<AppointmentDto>(violation);

        var endTime = request.NewStartTime.AddMinutes(appointment.DurationMinutes);

        if (await _appointments.HasConflictAsync(
                appointment.DoctorId, request.NewDate, request.NewStartTime, endTime, appointment.Id, cancellationToken))
            return Result.Failure<AppointmentDto>(BookingConflicts.DoctorBusy);

        if (await _appointments.HasPatientConflictAsync(
                appointment.PatientId, request.NewDate, request.NewStartTime, endTime, appointment.Id, cancellationToken))
            return Result.Failure<AppointmentDto>(BookingConflicts.PatientBusy);

        var previousDate = appointment.ScheduledDate;
        var previousStart = appointment.StartTime;

        try
        {
            appointment.Reschedule(request.NewDate, request.NewStartTime);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<AppointmentDto>(LifecycleErrors.InvalidOperation(ex.Message));
        }

        await _appointments.UpdateAsync(appointment, cancellationToken);
        await _eventBus.PublishAsync(AppointmentEventFactory.Rescheduled(appointment, previousDate, previousStart), cancellationToken);

        return Result.Success(AppointmentMapper.ToDto(appointment));
    }
}

/// <summary>
/// Completa la atención de un turno. Lo hace el personal de salud o un administrador, el día del turno
/// o después. Si el turno todavía no estaba "en atención", se inicia y se completa en un solo paso.
/// </summary>
public class CompleteAppointmentCommandHandler : ICommandHandler<CompleteAppointmentCommand>
{
    private readonly IAppointmentRepository _appointments;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;
    private readonly BookingClock _clock;

    public CompleteAppointmentCommandHandler(
        IAppointmentRepository appointments, ICurrentUserService currentUser, IEventBus eventBus, BookingClock clock)
    {
        _appointments = appointments;
        _currentUser = currentUser;
        _eventBus = eventBus;
        _clock = clock;
    }

    public async Task<Result> Handle(CompleteAppointmentCommand request, CancellationToken cancellationToken)
    {
        if (!AppointmentAccess.IsStaff(_currentUser))
            return Result.Failure(AppointmentAccess.StaffForbidden);

        var appointment = await _appointments.GetByIdAsync(request.AppointmentId, cancellationToken);
        if (appointment is null)
            return Result.Failure(AppointmentAccess.AppointmentNotFound);

        if (appointment.ScheduledDate.Date > _clock.Today)
            return Result.Failure(LifecycleErrors.NotDueYet);

        try
        {
            if (appointment.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed or AppointmentStatus.Rescheduled)
                appointment.StartAttention();

            appointment.Complete(request.Notes);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure(LifecycleErrors.InvalidOperation(ex.Message));
        }

        await _appointments.UpdateAsync(appointment, cancellationToken);
        await _eventBus.PublishAsync(AppointmentEventFactory.Completed(appointment), cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// Marca que el paciente no se presentó. Lo hace el personal de salud o un administrador, y solo
/// cuando la hora del turno ya pasó.
/// </summary>
public class MarkNoShowCommandHandler : ICommandHandler<MarkNoShowCommand>
{
    private readonly IAppointmentRepository _appointments;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;
    private readonly BookingClock _clock;

    public MarkNoShowCommandHandler(
        IAppointmentRepository appointments, ICurrentUserService currentUser, IEventBus eventBus, BookingClock clock)
    {
        _appointments = appointments;
        _currentUser = currentUser;
        _eventBus = eventBus;
        _clock = clock;
    }

    public async Task<Result> Handle(MarkNoShowCommand request, CancellationToken cancellationToken)
    {
        if (!AppointmentAccess.IsStaff(_currentUser))
            return Result.Failure(AppointmentAccess.StaffForbidden);

        var appointment = await _appointments.GetByIdAsync(request.AppointmentId, cancellationToken);
        if (appointment is null)
            return Result.Failure(AppointmentAccess.AppointmentNotFound);

        if (appointment.ScheduledDate.Date + appointment.StartTime.ToTimeSpan() > _clock.LocalNow)
            return Result.Failure(LifecycleErrors.NotStartedYet);

        try
        {
            appointment.MarkAsNoShow();
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure(LifecycleErrors.InvalidOperation(ex.Message));
        }

        await _appointments.UpdateAsync(appointment, cancellationToken);
        await _eventBus.PublishAsync(AppointmentEventFactory.NoShow(appointment), cancellationToken);
        return Result.Success();
    }
}
