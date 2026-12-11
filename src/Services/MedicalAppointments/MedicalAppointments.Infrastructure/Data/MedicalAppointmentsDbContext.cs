using CityServicesHub.BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;

namespace MedicalAppointments.Infrastructure.Data;

/// <summary>
/// DbContext para el servicio de Turnos Médicos.
/// </summary>
public class MedicalAppointmentsDbContext : DbContext
{
    public MedicalAppointmentsDbContext(DbContextOptions<MedicalAppointmentsDbContext> options) 
        : base(options)
    {
    }

    public DbSet<HealthCenter> HealthCenters => Set<HealthCenter>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<DoctorSchedule> DoctorSchedules => Set<DoctorSchedule>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    /// <summary>
    /// Compara las listas por contenido. Sin esto EF las compara por referencia y no detecta que se agregó o
    /// quitó un elemento de una lista ya cargada: el cambio no se guardaría (los repositorios no llaman a
    /// Update() sobre entidades ya rastreadas).
    /// </summary>
    private static ValueComparer<List<T>> ListComparer<T>() => new(
        (left, right) => ReferenceEquals(left, right) || (left != null && right != null && left.SequenceEqual(right)),
        list => list.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
        list => list.ToList());

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Registro de auditoría (solo agregar), ver BuildingBlocks/Auditing
        modelBuilder.ApplyAuditing();

        // HealthCenter
        modelBuilder.Entity<HealthCenter>(entity =>
        {
            entity.ToTable("HealthCenters");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Code).HasMaxLength(50).IsRequired();
            entity.HasIndex(e => e.Code).IsUnique();
            entity.Property(e => e.Address).HasMaxLength(500);
            entity.Property(e => e.City).HasMaxLength(100);
            entity.Property(e => e.Province).HasMaxLength(100);
            entity.Property(e => e.PhoneNumber).HasMaxLength(50);
            entity.Property(e => e.Email).HasMaxLength(256);
            
            entity.OwnsOne(e => e.Location, loc =>
            {
                loc.Property(l => l.Latitude).HasColumnName("Latitude");
                loc.Property(l => l.Longitude).HasColumnName("Longitude");
            });
            
            entity.Property("_specialties").HasColumnName("Specialties").HasColumnType("jsonb")
                .Metadata.SetValueComparer(ListComparer<MedicalSpecialty>());
            entity.HasQueryFilter(e => !e.IsDeleted);
        });

        // Doctor
        modelBuilder.Entity<Doctor>(entity =>
        {
            entity.ToTable("Doctors");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FirstName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.LastName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.LicenseNumber).HasMaxLength(50).IsRequired();
            entity.HasIndex(e => e.LicenseNumber).IsUnique();
            entity.Property(e => e.Email).HasMaxLength(256);
            entity.Property(e => e.PhoneNumber).HasMaxLength(50);
            
            entity.Property("_secondarySpecialties").HasColumnName("SecondarySpecialties").HasColumnType("jsonb")
                .Metadata.SetValueComparer(ListComparer<MedicalSpecialty>());
            entity.Property("_healthCenterIds").HasColumnName("HealthCenterIds").HasColumnType("jsonb")
                .Metadata.SetValueComparer(ListComparer<Guid>());
            
            entity.HasMany(e => e.Schedules).WithOne().HasForeignKey(s => s.DoctorId);
            entity.HasQueryFilter(e => !e.IsDeleted);
        });

        // DoctorSchedule
        modelBuilder.Entity<DoctorSchedule>(entity =>
        {
            entity.ToTable("DoctorSchedules");
            entity.HasKey(e => e.Id);

            // El Id lo asigna el dominio (Guid.NewGuid()): sin esto EF cree que un horario nuevo ya
            // existe y emite un UPDATE en lugar de un INSERT.
            entity.Property(e => e.Id).ValueGeneratedNever();
            
            entity.OwnsOne(e => e.TimeSlot, ts =>
            {
                ts.Property(t => t.StartTime).HasColumnName("StartTime");
                ts.Property(t => t.EndTime).HasColumnName("EndTime");
            });
        });

        // Appointment
        modelBuilder.Entity<Appointment>(entity =>
        {
            entity.ToTable("Appointments");
            entity.HasKey(e => e.Id);
            
            entity.Property(e => e.PatientName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.PatientDocumentNumber).HasMaxLength(20).IsRequired();
            entity.Property(e => e.PatientPhoneNumber).HasMaxLength(50);
            entity.Property(e => e.PatientEmail).HasMaxLength(256);
            entity.Property(e => e.DoctorName).HasMaxLength(200);
            entity.Property(e => e.HealthCenterName).HasMaxLength(200);
            entity.Property(e => e.Reason).HasMaxLength(1000);
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.Property(e => e.CancellationReason).HasMaxLength(500);

            // Fecha de calendario del turno (la hora está en StartTime): se guarda como `date` para que
            // no dependa del Kind/zona horaria de la fecha recibida y las comparaciones por día sean exactas.
            entity.Property(e => e.ScheduledDate).HasColumnType("date");
            
            entity.HasIndex(e => e.PatientId);
            entity.HasIndex(e => e.DoctorId);
            entity.HasIndex(e => e.HealthCenterId);
            entity.HasIndex(e => e.ScheduledDate);
            entity.HasIndex(e => new { e.DoctorId, e.ScheduledDate });
            
            entity.HasQueryFilter(e => !e.IsDeleted);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<CityServicesHub.BuildingBlocks.Common.Domain.AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.SetCreatedInfo(null);
                    break;
                case EntityState.Modified:
                    entry.Entity.SetUpdatedInfo(null);
                    break;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
