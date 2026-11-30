using CityServicesHub.BuildingBlocks.Common.Application;

namespace MedicalAppointments.Application.Booking;

/// <summary>Conflictos de horario con otros turnos (se responden como 409).</summary>
public static class BookingConflicts
{
    public static readonly Error DoctorBusy = new(
        "Appointment.Conflict", "Ya existe un turno agendado en ese horario para el médico seleccionado.");

    public static readonly Error PatientBusy = new(
        "Appointment.PatientConflict", "El paciente ya tiene un turno que se superpone con ese horario.");
}
