using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Behaviors;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Interfaces;
using MedicalAppointments.Domain.ValueObjects;

namespace MedicalAppointments.Application.Admin;

// ---- comandos ----

/// <summary>
/// Agrega un horario de atención de un médico en un centro de salud para un día de la semana. El médico
/// debe estar asignado al centro y el horario no puede superponerse con otro del mismo día y centro.
/// </summary>
public record AddDoctorScheduleCommand(
    Guid DoctorId,
    Guid HealthCenterId,
    DayOfWeek DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int MaxAppointmentsPerSlot) : ICommand<DoctorScheduleDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "AddDoctorSchedule";
    public string AuditResourceType => "DoctorSchedule";
    public string? AuditDetails => $"doctorId={DoctorId};healthCenterId={HealthCenterId};day={DayOfWeek};{StartTime:HH:mm}-{EndTime:HH:mm}";
}

/// <summary>Elimina un horario. No se puede si hay turnos pendientes ese día de la semana en ese centro.</summary>
public record RemoveDoctorScheduleCommand(Guid DoctorId, Guid ScheduleId) : ICommand, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "RemoveDoctorSchedule";
    public string AuditResourceType => "DoctorSchedule";
    public string? AuditResourceId => ScheduleId.ToString();
    public string? AuditDetails => $"doctorId={DoctorId}";
}

/// <summary>Activa o desactiva un horario. Desactivarlo tiene la misma restricción que eliminarlo.</summary>
public record SetDoctorScheduleActiveCommand(Guid DoctorId, Guid ScheduleId, bool Active) : ICommand, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Active ? "ActivateDoctorSchedule" : "DeactivateDoctorSchedule";
    public string AuditResourceType => "DoctorSchedule";
    public string? AuditResourceId => ScheduleId.ToString();
    public string? AuditDetails => $"doctorId={DoctorId}";
}

// ---- handlers ----

public class AddDoctorScheduleCommandHandler : ICommandHandler<AddDoctorScheduleCommand, DoctorScheduleDto>
{
    private readonly IDoctorRepository _doctors;

    public AddDoctorScheduleCommandHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result<DoctorScheduleDto>> Handle(AddDoctorScheduleCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<DoctorScheduleDto>(AdminErrors.DoctorNotFound);

        if (!doctor.WorksAt(request.HealthCenterId))
            return Result.Failure<DoctorScheduleDto>(AdminErrors.DoctorNotAtHealthCenter);

        DoctorSchedule schedule;
        try
        {
            var slot = TimeSlot.Create(request.StartTime, request.EndTime);
            if (slot.DurationInMinutes < doctor.DefaultAppointmentDuration)
                return Result.Failure<DoctorScheduleDto>(AdminErrors.ScheduleTooShort);

            schedule = new DoctorSchedule(doctor.Id, request.HealthCenterId, request.DayOfWeek, slot, request.MaxAppointmentsPerSlot);
            doctor.AddSchedule(schedule);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<DoctorScheduleDto>(AdminErrors.Invalid(ex.Message));
        }
        catch (InvalidOperationException)
        {
            return Result.Failure<DoctorScheduleDto>(AdminErrors.ScheduleOverlaps);
        }

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(schedule));
    }
}

public class RemoveDoctorScheduleCommandHandler : ICommandHandler<RemoveDoctorScheduleCommand>
{
    private readonly IDoctorRepository _doctors;
    private readonly IAppointmentRepository _appointments;
    private readonly BookingClock _clock;

    public RemoveDoctorScheduleCommandHandler(IDoctorRepository doctors, IAppointmentRepository appointments, BookingClock clock)
    {
        _doctors = doctors;
        _appointments = appointments;
        _clock = clock;
    }

    public async Task<Result> Handle(RemoveDoctorScheduleCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure(AdminErrors.DoctorNotFound);

        var schedule = doctor.Schedules.FirstOrDefault(s => s.Id == request.ScheduleId);
        if (schedule is null)
            return Result.Failure(AdminErrors.ScheduleNotFound);

        if (await _appointments.HasUpcomingAsync(doctor.Id, schedule.HealthCenterId, schedule.DayOfWeek, _clock.Today, cancellationToken))
            return Result.Failure(AdminErrors.DoctorHasUpcomingAppointments);

        doctor.RemoveSchedule(schedule.Id);
        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success();
    }
}

public class SetDoctorScheduleActiveCommandHandler : ICommandHandler<SetDoctorScheduleActiveCommand>
{
    private readonly IDoctorRepository _doctors;
    private readonly IAppointmentRepository _appointments;
    private readonly BookingClock _clock;

    public SetDoctorScheduleActiveCommandHandler(IDoctorRepository doctors, IAppointmentRepository appointments, BookingClock clock)
    {
        _doctors = doctors;
        _appointments = appointments;
        _clock = clock;
    }

    public async Task<Result> Handle(SetDoctorScheduleActiveCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure(AdminErrors.DoctorNotFound);

        var schedule = doctor.Schedules.FirstOrDefault(s => s.Id == request.ScheduleId);
        if (schedule is null)
            return Result.Failure(AdminErrors.ScheduleNotFound);

        if (request.Active)
        {
            var overlaps = doctor.Schedules.Any(s => s.Id != schedule.Id && s.IsActive
                && s.HealthCenterId == schedule.HealthCenterId && s.DayOfWeek == schedule.DayOfWeek
                && s.TimeSlot.Overlaps(schedule.TimeSlot));
            if (overlaps)
                return Result.Failure(AdminErrors.ScheduleOverlaps);

            schedule.Activate();
        }
        else
        {
            if (await _appointments.HasUpcomingAsync(doctor.Id, schedule.HealthCenterId, schedule.DayOfWeek, _clock.Today, cancellationToken))
                return Result.Failure(AdminErrors.DoctorHasUpcomingAppointments);

            schedule.Deactivate();
        }

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success();
    }
}
