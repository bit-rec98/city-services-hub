using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.ValueObjects;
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
/// Carga centros de salud, médicos y horarios de demostración para poder reservar turnos sin crear el
/// catálogo a mano. Es idempotente entidad por entidad (cada una se identifica por su Id fijo): solo
/// agrega lo que falta y no toca lo que ya existe. Solo es para entornos de demostración y desarrollo;
/// se activa con <c>Seed:DemoData=true</c>.
/// </summary>
public static class DemoDataSeeder
{
    private static readonly DayOfWeek[] Weekdays =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
    };

    private sealed record ScheduleSpec(Guid HealthCenterId, DayOfWeek[] Days, TimeOnly Start, TimeOnly End);

    /// <summary>Devuelve <c>true</c> si agregó algo y <c>false</c> si todo ya existía.</summary>
    public static async Task<bool> SeedAsync(MedicalAppointmentsDbContext db, CancellationToken cancellationToken = default)
    {
        var changed = false;

        changed |= await EnsureHealthCenterAsync(db, DemoData.HealthCenterNorteId,
            "Centro de Salud Norte", "CSN-001", "Av. Sabattini 1200",
            new[] { MedicalSpecialty.GeneralMedicine, MedicalSpecialty.Pediatrics, MedicalSpecialty.Cardiology }, cancellationToken);

        changed |= await EnsureHealthCenterAsync(db, DemoData.HealthCenterSurId,
            "Hospital Municipal Sur", "HMS-001", "Calle Corrientes 450",
            new[] { MedicalSpecialty.GeneralMedicine, MedicalSpecialty.Dermatology }, cancellationToken);

        changed |= await EnsureDoctorAsync(db, DemoData.DoctorGeneralId, "Ana", "García", "MP-1001",
            MedicalSpecialty.GeneralMedicine, 30, new[]
            {
                new ScheduleSpec(DemoData.HealthCenterNorteId, Weekdays, new TimeOnly(8, 0), new TimeOnly(12, 0)),
                new ScheduleSpec(DemoData.HealthCenterSurId, new[] { DayOfWeek.Monday, DayOfWeek.Wednesday }, new TimeOnly(14, 0), new TimeOnly(18, 0))
            }, cancellationToken);

        changed |= await EnsureDoctorAsync(db, DemoData.DoctorPediatricsId, "Luis", "Fernández", "MP-1002",
            MedicalSpecialty.Pediatrics, 20, new[]
            {
                new ScheduleSpec(DemoData.HealthCenterNorteId, Weekdays, new TimeOnly(14, 0), new TimeOnly(18, 0))
            }, cancellationToken);

        changed |= await EnsureDoctorAsync(db, DemoData.DoctorCardiologyId, "Marta", "Ruiz", "MP-1003",
            MedicalSpecialty.Cardiology, 30, new[]
            {
                new ScheduleSpec(DemoData.HealthCenterNorteId, new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday }, new TimeOnly(8, 0), new TimeOnly(13, 0))
            }, cancellationToken);

        changed |= await EnsureDoctorAsync(db, DemoData.DoctorDermatologyId, "Pablo", "Sosa", "MP-1004",
            MedicalSpecialty.Dermatology, 30, new[]
            {
                new ScheduleSpec(DemoData.HealthCenterSurId, Weekdays, new TimeOnly(9, 0), new TimeOnly(13, 0))
            }, cancellationToken);

        if (changed)
            await db.SaveChangesAsync(cancellationToken);

        return changed;
    }

    private static async Task<bool> EnsureHealthCenterAsync(
        MedicalAppointmentsDbContext db, Guid id, string name, string code, string address,
        MedicalSpecialty[] specialties, CancellationToken cancellationToken)
    {
        if (await db.HealthCenters.AnyAsync(c => c.Id == id, cancellationToken))
            return false;

        var center = HealthCenter.Create(name, code, address, "Córdoba", "Córdoba", id);
        foreach (var specialty in specialties)
            center.AddSpecialty(specialty);

        db.HealthCenters.Add(center);
        return true;
    }

    private static async Task<bool> EnsureDoctorAsync(
        MedicalAppointmentsDbContext db, Guid id, string firstName, string lastName, string license,
        MedicalSpecialty specialty, int appointmentMinutes, ScheduleSpec[] schedules, CancellationToken cancellationToken)
    {
        var doctor = await db.Doctors.Include(d => d.Schedules).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        var changed = false;

        if (doctor is null)
        {
            doctor = Doctor.Create(firstName, lastName, license, specialty, id);
            doctor.SetDefaultAppointmentDuration(appointmentMinutes);
            db.Doctors.Add(doctor);
            changed = true;
        }

        foreach (var spec in schedules)
        {
            if (!doctor.WorksAt(spec.HealthCenterId))
            {
                doctor.AssignToHealthCenter(spec.HealthCenterId);
                changed = true;
            }

            foreach (var day in spec.Days)
            {
                var exists = doctor.Schedules.Any(s => s.HealthCenterId == spec.HealthCenterId && s.DayOfWeek == day);
                if (exists)
                    continue;

                doctor.AddSchedule(new DoctorSchedule(doctor.Id, spec.HealthCenterId, day, TimeSlot.Create(spec.Start, spec.End)));
                changed = true;
            }
        }

        return changed;
    }
}
