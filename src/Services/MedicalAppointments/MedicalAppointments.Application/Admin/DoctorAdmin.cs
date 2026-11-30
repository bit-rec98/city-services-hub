using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Behaviors;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.Interfaces;
using MedicalAppointments.Domain.ValueObjects;

namespace MedicalAppointments.Application.Admin;

// ---- comandos y consultas ----

/// <summary>Da de alta un médico. La matrícula es única.</summary>
public record CreateDoctorCommand(
    string FirstName,
    string LastName,
    string LicenseNumber,
    MedicalSpecialty PrimarySpecialty,
    string? Email,
    string? PhoneNumber,
    int? DefaultAppointmentDuration,
    IReadOnlyCollection<Guid> HealthCenterIds) : ICommand<DoctorDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "CreateDoctor";
    public string AuditResourceType => "Doctor";
    public string? AuditDetails => $"license={LicenseNumber}";
}

/// <summary>Actualiza los datos de un médico.</summary>
public record UpdateDoctorCommand(
    Guid DoctorId,
    string FirstName,
    string LastName,
    string LicenseNumber,
    MedicalSpecialty PrimarySpecialty,
    string? Email,
    string? PhoneNumber,
    int DefaultAppointmentDuration) : ICommand<DoctorDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "UpdateDoctor";
    public string AuditResourceType => "Doctor";
    public string? AuditResourceId => DoctorId.ToString();
}

/// <summary>Activa o desactiva un médico. Uno inactivo no admite reservas nuevas.</summary>
public record SetDoctorActiveCommand(Guid DoctorId, bool Active) : ICommand, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Active ? "ActivateDoctor" : "DeactivateDoctor";
    public string AuditResourceType => "Doctor";
    public string? AuditResourceId => DoctorId.ToString();
}

/// <summary>Asigna o quita a un médico de un centro de salud.</summary>
public record ChangeDoctorHealthCenterCommand(Guid DoctorId, Guid HealthCenterId, bool Assign)
    : ICommand<DoctorDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Assign ? "AssignDoctorToHealthCenter" : "RemoveDoctorFromHealthCenter";
    public string AuditResourceType => "Doctor";
    public string? AuditResourceId => DoctorId.ToString();
    public string? AuditDetails => $"healthCenterId={HealthCenterId}";
}

/// <summary>Agrega o quita una especialidad secundaria del médico.</summary>
public record ChangeDoctorSpecialtyCommand(Guid DoctorId, MedicalSpecialty Specialty, bool Add)
    : ICommand<DoctorDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Add ? "AddDoctorSpecialty" : "RemoveDoctorSpecialty";
    public string AuditResourceType => "Doctor";
    public string? AuditResourceId => DoctorId.ToString();
    public string? AuditDetails => $"specialty={Specialty}";
}

public record GetDoctorByIdQuery(Guid DoctorId) : IQuery<DoctorDto>, IAdministratorRequest;

/// <summary>Lista todos los médicos, incluidos los inactivos, con filtros opcionales.</summary>
public record ListDoctorsForAdminQuery(MedicalSpecialty? Specialty, Guid? HealthCenterId, bool IncludeInactive)
    : IQuery<IEnumerable<DoctorDto>>, IAdministratorRequest;

// ---- handlers ----

public class CreateDoctorCommandHandler : ICommandHandler<CreateDoctorCommand, DoctorDto>
{
    private readonly IDoctorRepository _doctors;
    private readonly IHealthCenterRepository _healthCenters;

    public CreateDoctorCommandHandler(IDoctorRepository doctors, IHealthCenterRepository healthCenters)
    {
        _doctors = doctors;
        _healthCenters = healthCenters;
    }

    public async Task<Result<DoctorDto>> Handle(CreateDoctorCommand request, CancellationToken cancellationToken)
    {
        if (await _doctors.GetByLicenseNumberAsync(request.LicenseNumber, cancellationToken) is not null)
            return Result.Failure<DoctorDto>(AdminErrors.LicenseExists);

        foreach (var centerId in request.HealthCenterIds.Distinct())
        {
            if (await _healthCenters.GetByIdAsync(centerId, cancellationToken) is null)
                return Result.Failure<DoctorDto>(AdminErrors.HealthCenterNotFound);
        }

        var doctor = Doctor.Create(request.FirstName, request.LastName, request.LicenseNumber, request.PrimarySpecialty);
        doctor.UpdateContactInfo(request.Email, request.PhoneNumber);

        if (request.DefaultAppointmentDuration.HasValue)
        {
            try
            {
                doctor.SetDefaultAppointmentDuration(request.DefaultAppointmentDuration.Value);
            }
            catch (ArgumentException ex)
            {
                return Result.Failure<DoctorDto>(AdminErrors.Invalid(ex.Message));
            }
        }

        foreach (var centerId in request.HealthCenterIds.Distinct())
            doctor.AssignToHealthCenter(centerId);

        await _doctors.AddAsync(doctor, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(doctor));
    }
}

public class UpdateDoctorCommandHandler : ICommandHandler<UpdateDoctorCommand, DoctorDto>
{
    private readonly IDoctorRepository _doctors;

    public UpdateDoctorCommandHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result<DoctorDto>> Handle(UpdateDoctorCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<DoctorDto>(AdminErrors.DoctorNotFound);

        var sameLicense = await _doctors.GetByLicenseNumberAsync(request.LicenseNumber, cancellationToken);
        if (sameLicense is not null && sameLicense.Id != doctor.Id)
            return Result.Failure<DoctorDto>(AdminErrors.LicenseExists);

        try
        {
            doctor.UpdateProfile(request.FirstName, request.LastName, request.LicenseNumber, request.PrimarySpecialty);
            doctor.UpdateContactInfo(request.Email, request.PhoneNumber);
            doctor.SetDefaultAppointmentDuration(request.DefaultAppointmentDuration);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<DoctorDto>(AdminErrors.Invalid(ex.Message));
        }

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(doctor));
    }
}

public class SetDoctorActiveCommandHandler : ICommandHandler<SetDoctorActiveCommand>
{
    private readonly IDoctorRepository _doctors;

    public SetDoctorActiveCommandHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result> Handle(SetDoctorActiveCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure(AdminErrors.DoctorNotFound);

        if (request.Active)
            doctor.Activate();
        else
            doctor.Deactivate();

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success();
    }
}

public class ChangeDoctorHealthCenterCommandHandler : ICommandHandler<ChangeDoctorHealthCenterCommand, DoctorDto>
{
    private readonly IDoctorRepository _doctors;
    private readonly IHealthCenterRepository _healthCenters;
    private readonly IAppointmentRepository _appointments;
    private readonly BookingClock _clock;

    public ChangeDoctorHealthCenterCommandHandler(
        IDoctorRepository doctors, IHealthCenterRepository healthCenters, IAppointmentRepository appointments, BookingClock clock)
    {
        _doctors = doctors;
        _healthCenters = healthCenters;
        _appointments = appointments;
        _clock = clock;
    }

    public async Task<Result<DoctorDto>> Handle(ChangeDoctorHealthCenterCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<DoctorDto>(AdminErrors.DoctorNotFound);

        if (request.Assign)
        {
            if (await _healthCenters.GetByIdAsync(request.HealthCenterId, cancellationToken) is null)
                return Result.Failure<DoctorDto>(AdminErrors.HealthCenterNotFound);

            doctor.AssignToHealthCenter(request.HealthCenterId);
        }
        else
        {
            // No se puede dejar sin atención a pacientes que ya tienen turno en ese centro.
            if (await _appointments.HasUpcomingAsync(doctor.Id, request.HealthCenterId, null, _clock.Today, cancellationToken))
                return Result.Failure<DoctorDto>(AdminErrors.DoctorHasUpcomingAppointments);

            doctor.RemoveFromHealthCenter(request.HealthCenterId);
            foreach (var schedule in doctor.Schedules.Where(s => s.HealthCenterId == request.HealthCenterId).ToList())
                doctor.RemoveSchedule(schedule.Id);
        }

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(doctor));
    }
}

public class ChangeDoctorSpecialtyCommandHandler : ICommandHandler<ChangeDoctorSpecialtyCommand, DoctorDto>
{
    private readonly IDoctorRepository _doctors;

    public ChangeDoctorSpecialtyCommandHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result<DoctorDto>> Handle(ChangeDoctorSpecialtyCommand request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<DoctorDto>(AdminErrors.DoctorNotFound);

        if (request.Add)
            doctor.AddSecondarySpecialty(request.Specialty);
        else
            doctor.RemoveSecondarySpecialty(request.Specialty);

        await _doctors.UpdateAsync(doctor, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(doctor));
    }
}

public class GetDoctorByIdQueryHandler : IQueryHandler<GetDoctorByIdQuery, DoctorDto>
{
    private readonly IDoctorRepository _doctors;

    public GetDoctorByIdQueryHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result<DoctorDto>> Handle(GetDoctorByIdQuery request, CancellationToken cancellationToken)
    {
        var doctor = await _doctors.GetByIdAsync(request.DoctorId, cancellationToken);
        return doctor is null
            ? Result.Failure<DoctorDto>(AdminErrors.DoctorNotFound)
            : Result.Success(AppointmentMapper.ToDto(doctor));
    }
}

public class ListDoctorsForAdminQueryHandler : IQueryHandler<ListDoctorsForAdminQuery, IEnumerable<DoctorDto>>
{
    private readonly IDoctorRepository _doctors;

    public ListDoctorsForAdminQueryHandler(IDoctorRepository doctors) => _doctors = doctors;

    public async Task<Result<IEnumerable<DoctorDto>>> Handle(ListDoctorsForAdminQuery request, CancellationToken cancellationToken)
    {
        var doctors = request.IncludeInactive
            ? await _doctors.GetAllAsync(cancellationToken)
            : await _doctors.GetActiveAsync(cancellationToken);

        if (request.Specialty.HasValue)
            doctors = doctors.Where(d => d.Handles(request.Specialty.Value));
        if (request.HealthCenterId.HasValue)
            doctors = doctors.Where(d => d.WorksAt(request.HealthCenterId.Value));

        var dtos = doctors
            .OrderBy(d => d.LastName).ThenBy(d => d.FirstName)
            .Select(AppointmentMapper.ToDto)
            .Select(d => d with { Schedules = Enumerable.Empty<DoctorScheduleDto>() })
            .ToList();

        return Result.Success<IEnumerable<DoctorDto>>(dtos);
    }
}
