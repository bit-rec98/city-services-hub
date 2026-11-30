using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Domain.Entities;

namespace MedicalAppointments.Application.Mappers;

/// <summary>Conversión de entidades de turnos y médicos a los DTO que se exponen por la API.</summary>
public static class AppointmentMapper
{
    public static AppointmentDto ToDto(Appointment appointment) => new()
    {
        Id = appointment.Id,
        PatientId = appointment.PatientId,
        PatientName = appointment.PatientName,
        PatientDocumentNumber = appointment.PatientDocumentNumber,
        PatientPhoneNumber = appointment.PatientPhoneNumber,
        PatientEmail = appointment.PatientEmail,
        DoctorId = appointment.DoctorId,
        DoctorName = appointment.DoctorName,
        Specialty = appointment.Specialty.ToString(),
        HealthCenterId = appointment.HealthCenterId,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate,
        StartTime = appointment.StartTime.ToString("HH:mm"),
        EndTime = appointment.EndTime.ToString("HH:mm"),
        DurationMinutes = appointment.DurationMinutes,
        Status = appointment.Status.ToString(),
        AttentionType = appointment.AttentionType.ToString(),
        Reason = appointment.Reason,
        Notes = appointment.Notes,
        CancellationReason = appointment.CancellationReason,
        CreatedAt = appointment.CreatedAt,
        ConfirmedAt = appointment.ConfirmedAt,
        CancelledAt = appointment.CancelledAt,
        CompletedAt = appointment.CompletedAt
    };

    public static DoctorDto ToDto(Doctor doctor) => new()
    {
        Id = doctor.Id,
        FirstName = doctor.FirstName,
        LastName = doctor.LastName,
        FullName = doctor.FullName,
        LicenseNumber = doctor.LicenseNumber,
        PrimarySpecialty = doctor.PrimarySpecialty.ToString(),
        Email = doctor.Email,
        PhoneNumber = doctor.PhoneNumber,
        DefaultAppointmentDuration = doctor.DefaultAppointmentDuration,
        IsActive = doctor.IsActive,
        SecondarySpecialties = doctor.SecondarySpecialties.Select(s => s.ToString()).ToList(),
        HealthCenterIds = doctor.HealthCenterIds.ToList(),
        Schedules = doctor.Schedules.Select(ToDto).ToList()
    };

    public static DoctorScheduleDto ToDto(DoctorSchedule schedule) => new()
    {
        Id = schedule.Id,
        HealthCenterId = schedule.HealthCenterId,
        DayOfWeek = schedule.DayOfWeek.ToString(),
        StartTime = schedule.TimeSlot.StartTime.ToString("HH:mm"),
        EndTime = schedule.TimeSlot.EndTime.ToString("HH:mm"),
        MaxAppointmentsPerSlot = schedule.MaxAppointmentsPerSlot,
        IsActive = schedule.IsActive
    };

    public static HealthCenterDto ToDto(HealthCenter center) => new()
    {
        Id = center.Id,
        Name = center.Name,
        Code = center.Code,
        Address = center.Address,
        City = center.City,
        Province = center.Province,
        PhoneNumber = center.PhoneNumber,
        Email = center.Email,
        Latitude = center.Location?.Latitude,
        Longitude = center.Location?.Longitude,
        IsActive = center.IsActive,
        Specialties = center.Specialties.Select(s => s.ToString()).ToList()
    };
}
