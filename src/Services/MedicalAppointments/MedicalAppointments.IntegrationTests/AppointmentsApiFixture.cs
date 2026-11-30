using CityServicesHub.IntegrationTests;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.ValueObjects;
using MedicalAppointments.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace MedicalAppointments.IntegrationTests;

/// <summary>
/// Arranca la API real de turnos contra un PostgreSQL desechable. Las migraciones se aplican al
/// iniciar, igual que con Database:MigrateOnStartup en Docker Compose.
/// </summary>
public sealed class AppointmentsApiFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly RedisFixture _redis = new();
    private ConnectionMultiplexer? _redisConnection;
    private WebApplicationFactory<Program>? _factory;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await _redis.InitializeAsync();
        _redisConnection = await ConnectionMultiplexer.ConnectAsync(_redis.ConnectionString);
        var connectionString = await _postgres.CreateServiceDatabaseAsync(
            "medical_appointments_db", "appointments_user", "it-appointments-pass");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("JwtSettings:SecretKey", TestJwt.SecretKey);
            builder.UseSetting("ConnectionStrings:MedicalAppointmentsDb", connectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("ConnectionStrings:Redis", _redis.ConnectionString);
            builder.UseSetting("Seed:DemoData", "true");
        });

        Client = _factory.CreateClient();
    }

    /// <summary>Crea un médico y un centro de salud nuevos, para que cada prueba tenga horarios propios.</summary>
    public async Task<(Guid DoctorId, Guid HealthCenterId)> SeedDoctorAndCenterAsync()
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>();

        var doctor = Doctor.Create("Ana", "García", $"MP-{Guid.NewGuid():N}", MedicalSpecialty.GeneralMedicine);
        doctor.SetDefaultAppointmentDuration(30);
        var center = HealthCenter.Create("Centro 1", $"C-{Guid.NewGuid():N}"[..20], "Calle 1", "Córdoba", "Córdoba");

        // El médico atiende en el centro todos los días de 00:00 a 23:30 (franjas de 30 minutos): así
        // cualquier horario "en punto" o "y media" de las pruebas es una franja válida.
        doctor.AssignToHealthCenter(center.Id);
        foreach (var day in Enum.GetValues<DayOfWeek>())
            doctor.AddSchedule(new DoctorSchedule(doctor.Id, center.Id, day, TimeSlot.Create(0, 0, 23, 30)));

        db.Doctors.Add(doctor);
        db.HealthCenters.Add(center);
        await db.SaveChangesAsync();

        return (doctor.Id, center.Id);
    }

    /// <summary>Borra los horarios de un médico, para simular una base sembrada antes de que existieran.</summary>
    public async Task RemoveSchedulesOfAsync(Guid doctorId)
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>();
        var doctor = await db.Doctors.Include(d => d.Schedules).SingleAsync(d => d.Id == doctorId);
        foreach (var schedule in doctor.Schedules.ToList())
            doctor.RemoveSchedule(schedule.Id);
        await db.SaveChangesAsync();
    }

    /// <summary>Cantidad de horarios de un médico.</summary>
    public async Task<int> CountSchedulesOfAsync(Guid doctorId)
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>();
        return await db.Set<DoctorSchedule>().CountAsync(s => s.DoctorId == doctorId);
    }

    /// <summary>Vuelve a ejecutar la carga de datos de demostración y dice si cargó algo.</summary>
    public async Task<bool> RunDemoSeedAgainAsync()
    {
        using var scope = _factory!.Services.CreateScope();
        return await DemoDataSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>());
    }

    /// <summary>Longitud actual del stream de eventos de turnos.</summary>
    public async Task<long> EventStreamLengthAsync() =>
        await _redisConnection!.GetDatabase().StreamLengthAsync("events:appointments");

    /// <summary>Entradas del stream de eventos que corresponden al turno indicado, en orden de publicación.</summary>
    public async Task<IReadOnlyList<PublishedEvent>> EventsForAsync(Guid appointmentId)
    {
        var entries = await _redisConnection!.GetDatabase().StreamRangeAsync("events:appointments");
        return entries
            .Select(entry => entry.Values.ToDictionary(v => (string)v.Name!, v => (string)v.Value!))
            .Where(fields => fields["payload"].Contains(appointmentId.ToString()))
            .Select(fields => new PublishedEvent(fields["type"], fields["payload"]))
            .ToList();
    }

    public async Task DisposeAsync()
    {
        _redisConnection?.Dispose();
        Client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
    }
}

/// <summary>Un evento leído del stream: su tipo y el JSON del payload.</summary>
public sealed record PublishedEvent(string Type, string Payload);
