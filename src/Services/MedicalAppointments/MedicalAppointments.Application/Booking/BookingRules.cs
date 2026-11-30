using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;

namespace MedicalAppointments.Application.Booking;

/// <summary>
/// Reglas de negocio para poder reservar (o reprogramar a) un turno. Es una función pura: no
/// accede a la base de datos. Los conflictos con otros turnos (del médico o del paciente) se
/// comprueban aparte, con el repositorio.
/// </summary>
public static class BookingRules
{
    /// <summary>Cuántos días hacia adelante se puede reservar.</summary>
    public const int MaxAdvanceDays = 90;

    public static readonly Error DoctorInactive = new("Booking.DoctorInactive", "El médico no está disponible.");
    public static readonly Error HealthCenterInactive = new("Booking.HealthCenterInactive", "El centro de salud no está disponible.");
    public static readonly Error DoctorNotAtHealthCenter = new("Booking.DoctorNotAtHealthCenter", "El médico no atiende en el centro de salud seleccionado.");
    public static readonly Error SpecialtyNotHandledByDoctor = new("Booking.SpecialtyMismatch", "El médico no atiende la especialidad seleccionada.");
    public static readonly Error SpecialtyNotOfferedByCenter = new("Booking.SpecialtyNotOffered", "El centro de salud no ofrece la especialidad seleccionada.");
    public static readonly Error InThePast = new("Booking.InThePast", "El turno debe ser en una fecha y hora futuras.");
    public static readonly Error TooFarAhead = new("Booking.TooFarAhead", $"Solo se pueden reservar turnos con hasta {MaxAdvanceDays} días de anticipación.");
    public static readonly Error OutsideSchedule = new("Booking.OutsideSchedule", "El horario elegido está fuera del horario de atención del médico.");
    public static readonly Error NotOnSlotGrid = new("Booking.NotOnSlot", "El horario elegido no coincide con una franja de atención del médico.");

    /// <summary>
    /// Valida el turno. Devuelve <c>null</c> si cumple todas las reglas, o el primer error encontrado.
    /// </summary>
    public static Error? Validate(
        Doctor doctor,
        HealthCenter healthCenter,
        MedicalSpecialty specialty,
        DateTime date,
        TimeOnly startTime,
        int durationMinutes,
        DateTime localNow)
    {
        if (!doctor.IsActive)
            return DoctorInactive;

        if (!healthCenter.IsActive)
            return HealthCenterInactive;

        if (!doctor.WorksAt(healthCenter.Id))
            return DoctorNotAtHealthCenter;

        if (!doctor.Handles(specialty))
            return SpecialtyNotHandledByDoctor;

        if (healthCenter.Specialties.Count > 0 && !healthCenter.Specialties.Contains(specialty))
            return SpecialtyNotOfferedByCenter;

        var start = date.Date + startTime.ToTimeSpan();
        if (start <= localNow)
            return InThePast;

        if (date.Date > localNow.Date.AddDays(MaxAdvanceDays))
            return TooFarAhead;

        var endTime = startTime.AddMinutes(durationMinutes);
        // AddMinutes en TimeOnly da la vuelta a medianoche: un turno que cruza la medianoche no cabe en ningún horario.
        var fitsInDay = endTime > startTime;

        var covering = doctor.ActiveSchedulesFor(healthCenter.Id, date.DayOfWeek)
            .FirstOrDefault(s => fitsInDay && s.TimeSlot.StartTime <= startTime && endTime <= s.TimeSlot.EndTime);

        if (covering is null)
            return OutsideSchedule;

        // El inicio debe caer en la grilla de franjas del horario (inicio + k × duración estándar del médico).
        var offsetMinutes = (startTime - covering.TimeSlot.StartTime).TotalMinutes;
        if (offsetMinutes % doctor.DefaultAppointmentDuration != 0)
            return NotOnSlotGrid;

        return null;
    }
}
