using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace MedicalAppointments.Infrastructure.Data;

/// <summary>
/// Identificadores fijos de los datos de demostración, para que la documentación, las pruebas y el
/// smoke test del compose puedan referirse a ellos.
/// </summary>
public static class DemoData
{
    public static readonly Guid HealthCenterNorteId = Guid.Parse("a1b2c3d4-0001-4000-8000-000000000001");
    public static readonly Guid HealthCenterSurId = Guid.Parse("a1b2c3d4-0001-4000-8000-000000000002");

    public static readonly Guid DoctorGeneralId = Guid.Parse("a1b2c3d4-0002-4000-8000-000000000001");
    public static readonly Guid DoctorPediatricsId = Guid.Parse("a1b2c3d4-0002-4000-8000-000000000002");
    public static readonly Guid DoctorCardiologyId = Guid.Parse("a1b2c3d4-0002-4000-8000-000000000003");
    public static readonly Guid DoctorDermatologyId = Guid.Parse("a1b2c3d4-0002-4000-8000-000000000004");
}

/// <summary>
/// Carga centros de salud y médicos de demostración para poder reservar turnos sin una API de
/// administración. Es idempotente: si ya hay centros de salud, no hace nada. Solo es para entornos
/// de demostración y desarrollo; se activa con <c>Seed:DemoData=true</c>.
/// </summary>
public static class DemoDataSeeder
{
    /// <summary>Devuelve <c>true</c> si cargó los datos y <c>false</c> si ya había datos.</summary>
    public static async Task<bool> SeedAsync(MedicalAppointmentsDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.HealthCenters.AnyAsync(cancellationToken))
            return false;

        var norte = HealthCenter.Create(
            "Centro de Salud Norte", "CSN-001", "Av. Sabattini 1200", "Córdoba", "Córdoba", DemoData.HealthCenterNorteId);
        norte.AddSpecialty(MedicalSpecialty.GeneralMedicine);
        norte.AddSpecialty(MedicalSpecialty.Pediatrics);
        norte.AddSpecialty(MedicalSpecialty.Cardiology);

        var sur = HealthCenter.Create(
            "Hospital Municipal Sur", "HMS-001", "Calle Corrientes 450", "Córdoba", "Córdoba", DemoData.HealthCenterSurId);
        sur.AddSpecialty(MedicalSpecialty.GeneralMedicine);
        sur.AddSpecialty(MedicalSpecialty.Dermatology);

        var general = Doctor.Create("Ana", "García", "MP-1001", MedicalSpecialty.GeneralMedicine, DemoData.DoctorGeneralId);
        general.AssignToHealthCenter(norte.Id);
        general.AssignToHealthCenter(sur.Id);

        var pediatrics = Doctor.Create("Luis", "Fernández", "MP-1002", MedicalSpecialty.Pediatrics, DemoData.DoctorPediatricsId);
        pediatrics.AssignToHealthCenter(norte.Id);

        var cardiology = Doctor.Create("Marta", "Ruiz", "MP-1003", MedicalSpecialty.Cardiology, DemoData.DoctorCardiologyId);
        cardiology.AssignToHealthCenter(norte.Id);

        var dermatology = Doctor.Create("Pablo", "Sosa", "MP-1004", MedicalSpecialty.Dermatology, DemoData.DoctorDermatologyId);
        dermatology.AssignToHealthCenter(sur.Id);

        db.HealthCenters.AddRange(norte, sur);
        db.Doctors.AddRange(general, pediatrics, cardiology, dermatology);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
