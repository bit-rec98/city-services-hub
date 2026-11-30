using CityServicesHub.BuildingBlocks.Common.Application;
using CityServicesHub.BuildingBlocks.Common.Interfaces;
using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Events;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Application.Security;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Interfaces;

namespace MedicalAppointments.Application.Commands;

/// <summary>
/// Handler para crear un turno médico.
/// </summary>
public class CreateAppointmentCommandHandler : ICommandHandler<CreateAppointmentCommand, AppointmentDto>
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IDoctorRepository _doctorRepository;
    private readonly IHealthCenterRepository _healthCenterRepository;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;
    private readonly BookingClock _clock;

    public CreateAppointmentCommandHandler(
        IAppointmentRepository appointmentRepository,
        IDoctorRepository doctorRepository,
        IHealthCenterRepository healthCenterRepository,
        ICurrentUserService currentUser,
        IEventBus eventBus,
        BookingClock clock)
    {
        _appointmentRepository = appointmentRepository;
        _doctorRepository = doctorRepository;
        _healthCenterRepository = healthCenterRepository;
        _currentUser = currentUser;
        _eventBus = eventBus;
        _clock = clock;
    }

    public async Task<Result<AppointmentDto>> Handle(
        CreateAppointmentCommand request, 
        CancellationToken cancellationToken)
    {
        // El titular del turno es el usuario autenticado. Solo un administrador puede
        // crear turnos a nombre de otro paciente; el PatientId del cuerpo no se confía.
        if (!AppointmentAccess.TryGetUserId(_currentUser, out var currentUserId))
            return Result.Failure<AppointmentDto>(AppointmentAccess.Unauthenticated);

        var patientId = AppointmentAccess.IsAdministrator(_currentUser) && request.PatientId != Guid.Empty
            ? request.PatientId
            : currentUserId;

        // Obtener médico
        var doctor = await _doctorRepository.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<AppointmentDto>(new Error("Doctor.NotFound", "El médico no fue encontrado."));

        // Obtener centro de salud
        var healthCenter = await _healthCenterRepository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        if (healthCenter is null)
            return Result.Failure<AppointmentDto>(new Error("HealthCenter.NotFound", "El centro de salud no fue encontrado."));

        // Calcular duración
        var duration = request.DurationMinutes ?? doctor.DefaultAppointmentDuration;
        var endTime = request.StartTime.AddMinutes(duration);

        // Reglas de reserva: médico y centro activos, el médico atiende ahí y esa especialidad,
        // horario de atención, franja válida, ni en el pasado ni demasiado lejos.
        var violation = BookingRules.Validate(
            doctor, healthCenter, request.Specialty, request.ScheduledDate, request.StartTime, duration, _clock.LocalNow);
        if (violation is not null)
            return Result.Failure<AppointmentDto>(violation);

        // Verificar conflictos
        var hasConflict = await _appointmentRepository.HasConflictAsync(
            request.DoctorId,
            request.ScheduledDate,
            request.StartTime,
            endTime,
            cancellationToken: cancellationToken);

        if (hasConflict)
            return Result.Failure<AppointmentDto>(BookingConflicts.DoctorBusy);

        // Un paciente no puede tener dos turnos superpuestos, aunque sean con médicos distintos.
        var patientBusy = await _appointmentRepository.HasPatientConflictAsync(
            patientId, request.ScheduledDate, request.StartTime, endTime, cancellationToken: cancellationToken);

        if (patientBusy)
            return Result.Failure<AppointmentDto>(BookingConflicts.PatientBusy);

        // Crear turno
        var appointment = Appointment.Create(
            patientId,
            request.PatientName,
            request.PatientDocumentNumber,
            request.DoctorId,
            doctor.FullName,
            request.Specialty,
            request.HealthCenterId,
            healthCenter.Name,
            request.ScheduledDate,
            request.StartTime,
            duration,
            request.AttentionType,
            request.Reason);

        appointment.SetPatientContact(request.PatientPhoneNumber, request.PatientEmail);

        await _appointmentRepository.AddAsync(appointment, cancellationToken);

        // Avisa a otros servicios (por ejemplo, Notifications) una vez guardado el turno.
        await _eventBus.PublishAsync(AppointmentEventFactory.Created(appointment), cancellationToken);

        // Mapear a DTO
        return Result.Success(AppointmentMapper.ToDto(appointment));
    }
}

/// <summary>
/// Handler para cancelar un turno.
/// </summary>
public class CancelAppointmentCommandHandler : ICommandHandler<CancelAppointmentCommand>
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;

    public CancelAppointmentCommandHandler(
        IAppointmentRepository appointmentRepository,
        ICurrentUserService currentUser,
        IEventBus eventBus)
    {
        _appointmentRepository = appointmentRepository;
        _currentUser = currentUser;
        _eventBus = eventBus;
    }

    public async Task<Result> Handle(CancelAppointmentCommand request, CancellationToken cancellationToken)
    {
        var appointment = await _appointmentRepository.GetByIdAsync(request.AppointmentId, cancellationToken);
        
        if (appointment is null || !AppointmentAccess.CanAccess(appointment, _currentUser))
            return Result.Failure(AppointmentAccess.AppointmentNotFound);

        if (!appointment.CanBeCancelled)
            return Result.Failure(new Error("Appointment.CannotCancel", "El turno no puede ser cancelado."));

        appointment.Cancel(request.Reason);
        await _appointmentRepository.UpdateAsync(appointment, cancellationToken);
        await _eventBus.PublishAsync(AppointmentEventFactory.Cancelled(appointment, request.Reason), cancellationToken);

        return Result.Success();
    }
}

/// <summary>
/// Handler para confirmar un turno.
/// </summary>
public class ConfirmAppointmentCommandHandler : ICommandHandler<ConfirmAppointmentCommand>
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly ICurrentUserService _currentUser;
    private readonly IEventBus _eventBus;

    public ConfirmAppointmentCommandHandler(
        IAppointmentRepository appointmentRepository,
        ICurrentUserService currentUser,
        IEventBus eventBus)
    {
        _appointmentRepository = appointmentRepository;
        _currentUser = currentUser;
        _eventBus = eventBus;
    }

    public async Task<Result> Handle(ConfirmAppointmentCommand request, CancellationToken cancellationToken)
    {
        var appointment = await _appointmentRepository.GetByIdAsync(request.AppointmentId, cancellationToken);
        
        if (appointment is null || !AppointmentAccess.CanAccess(appointment, _currentUser))
            return Result.Failure(AppointmentAccess.AppointmentNotFound);

        try
        {
            appointment.Confirm();
            await _appointmentRepository.UpdateAsync(appointment, cancellationToken);
            await _eventBus.PublishAsync(AppointmentEventFactory.Confirmed(appointment), cancellationToken);
            return Result.Success();
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure(new Error("Appointment.InvalidOperation", ex.Message));
        }
    }
}
