using CityServicesHub.BuildingBlocks.Common.Application;

namespace MedicalAppointments.Application.Admin;

/// <summary>Errores de la administración del catálogo de turnos (centros, médicos y horarios).</summary>
public static class AdminErrors
{
    public static readonly Error HealthCenterNotFound = new("HealthCenter.NotFound", "El centro de salud no fue encontrado.");
    public static readonly Error DoctorNotFound = new("Doctor.NotFound", "El médico no fue encontrado.");
    public static readonly Error ScheduleNotFound = new("Schedule.NotFound", "El horario no fue encontrado.");

    public static readonly Error HealthCenterCodeExists = new("HealthCenter.CodeExists", "Ya existe un centro de salud con ese código.");
    public static readonly Error LicenseExists = new("Doctor.LicenseExists", "Ya existe un médico con esa matrícula.");
    public static readonly Error ScheduleOverlaps = new("Schedule.Overlap", "El horario se superpone con otro existente del médico en ese centro y día.");

    public static readonly Error DoctorHasUpcomingAppointments = new(
        "Doctor.HasUpcomingAppointments",
        "El médico tiene turnos pendientes en ese centro; cancélalos o reprográmalos antes de continuar.");

    public static readonly Error DoctorNotAtHealthCenter = new(
        "Schedule.DoctorNotAtHealthCenter", "El médico no está asignado a ese centro de salud.");

    public static readonly Error ScheduleTooShort = new(
        "Schedule.TooShort", "El horario es más corto que la duración estándar del turno del médico.");

    public static Error Invalid(string message) => new("Admin.Invalid", message);
}
