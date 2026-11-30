using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Domain.Interfaces;

namespace MedicalAppointments.Application.Queries;

/// <summary>
/// Lista los médicos disponibles para reservar, filtrando por especialidad y centro de salud.
/// </summary>
public class GetDoctorsQueryHandler : IQueryHandler<GetDoctorsQuery, IEnumerable<DoctorDto>>
{
    private readonly IDoctorRepository _doctorRepository;

    public GetDoctorsQueryHandler(IDoctorRepository doctorRepository)
    {
        _doctorRepository = doctorRepository;
    }

    public async Task<Result<IEnumerable<DoctorDto>>> Handle(GetDoctorsQuery request, CancellationToken cancellationToken)
    {
        var doctors = request.ActiveOnly
            ? await _doctorRepository.GetActiveAsync(cancellationToken)
            : await _doctorRepository.GetAllAsync(cancellationToken);

        if (request.Specialty.HasValue)
            doctors = doctors.Where(d => d.Handles(request.Specialty.Value));

        if (request.HealthCenterId.HasValue)
            doctors = doctors.Where(d => d.WorksAt(request.HealthCenterId.Value));

        var dtos = doctors
            .OrderBy(d => d.LastName).ThenBy(d => d.FirstName)
            .Select(AppointmentMapper.ToDto)
            .Select(d => d with { Schedules = Enumerable.Empty<DoctorScheduleDto>() }) // el listado no incluye los horarios
            .ToList();

        return Result.Success<IEnumerable<DoctorDto>>(dtos);
    }
}

/// <summary>
/// Calcula las franjas libres de un médico en un centro de salud y un día.
/// </summary>
public class GetAvailableSlotsQueryHandler : IQueryHandler<GetAvailableSlotsQuery, IEnumerable<AvailableSlotDto>>
{
    public static readonly Error DoctorNotFound = new("Doctor.NotFound", "El médico no fue encontrado.");
    public static readonly Error HealthCenterNotFound = new("HealthCenter.NotFound", "El centro de salud no fue encontrado.");

    private readonly IDoctorRepository _doctorRepository;
    private readonly IHealthCenterRepository _healthCenterRepository;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly BookingClock _clock;

    public GetAvailableSlotsQueryHandler(
        IDoctorRepository doctorRepository,
        IHealthCenterRepository healthCenterRepository,
        IAppointmentRepository appointmentRepository,
        BookingClock clock)
    {
        _doctorRepository = doctorRepository;
        _healthCenterRepository = healthCenterRepository;
        _appointmentRepository = appointmentRepository;
        _clock = clock;
    }

    public async Task<Result<IEnumerable<AvailableSlotDto>>> Handle(
        GetAvailableSlotsQuery request, CancellationToken cancellationToken)
    {
        var doctor = await _doctorRepository.GetByIdAsync(request.DoctorId, cancellationToken);
        if (doctor is null)
            return Result.Failure<IEnumerable<AvailableSlotDto>>(DoctorNotFound);

        var center = await _healthCenterRepository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        if (center is null)
            return Result.Failure<IEnumerable<AvailableSlotDto>>(HealthCenterNotFound);

        // Un médico o un centro inactivo, o un médico que no atiende ahí, no ofrece franjas.
        var offersSlots = doctor.IsActive && center.IsActive && doctor.WorksAt(center.Id)
            && (!request.Specialty.HasValue || doctor.Handles(request.Specialty.Value))
            && request.Date.Date >= _clock.Today
            && request.Date.Date <= _clock.Today.AddDays(BookingRules.MaxAdvanceDays);

        if (!offersSlots)
            return Result.Success<IEnumerable<AvailableSlotDto>>(Array.Empty<AvailableSlotDto>());

        var appointments = await _appointmentRepository.GetByDoctorAsync(doctor.Id, request.Date.Date, cancellationToken);
        var slots = AvailableSlotsCalculator.Calculate(doctor, center.Id, request.Date.Date, appointments, _clock.LocalNow);

        var dtos = slots.Select(slot => new AvailableSlotDto
        {
            Date = request.Date.Date,
            StartTime = slot.Start.ToString("HH:mm"),
            EndTime = slot.End.ToString("HH:mm"),
            DoctorId = doctor.Id,
            DoctorName = doctor.FullName,
            HealthCenterId = center.Id,
            HealthCenterName = center.Name
        }).ToList();

        return Result.Success<IEnumerable<AvailableSlotDto>>(dtos);
    }
}
