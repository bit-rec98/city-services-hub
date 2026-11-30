namespace MedicalAppointments.API;

/// <summary>
/// Políticas de autorización del servicio de turnos. Los roles vienen del token (claim de rol) emitido por
/// Identity; cada política agrupa quién puede hacer qué dentro del tema "turnos".
/// </summary>
public static class AppointmentsPolicies
{
    /// <summary>Administra el catálogo (centros, médicos, horarios) y ve todos los turnos.</summary>
    public const string Admin = "AppointmentsAdmin";

    /// <summary>Personal que atiende: completa turnos, marca ausencias y consulta la agenda.</summary>
    public const string Staff = "AppointmentsStaff";

    public static readonly string[] AdminRoles = { "Administrator", "SuperAdmin" };
    public static readonly string[] StaffRoles = { "Administrator", "SuperAdmin", "HealthWorker" };
}
