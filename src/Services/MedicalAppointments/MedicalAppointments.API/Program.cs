using CityServicesHub.BuildingBlocks.EventBus;
using CityServicesHub.BuildingBlocks.Logging;
using CityServicesHub.BuildingBlocks.Security;
using MedicalAppointments.API;
using Microsoft.EntityFrameworkCore;
using MedicalAppointments.Infrastructure.Data;
using MedicalAppointments.Application;
using MedicalAppointments.Infrastructure;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Configurar Serilog
builder.Host.UseSerilogLogging();

// Agregar servicios
// Los enums aceptan su nombre o su número en el JSON ("Monday" o 1)
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Medical Appointments API", Version = "v1" });
});

// JWT Authentication (validación compartida entre servicios)
builder.Services.AddCityServicesJwtAuthentication(builder.Configuration);
builder.Services.AddCityServicesCurrentUser();

// Políticas por tema: el catálogo lo administran Administrator/SuperAdmin; completar turnos y marcar
// ausencias, también HealthWorker.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AppointmentsPolicies.Admin, policy => policy.RequireRole(AppointmentsPolicies.AdminRoles))
    .AddPolicy(AppointmentsPolicies.Staff, policy => policy.RequireRole(AppointmentsPolicies.StaffRoles));

// Servicios de capas Application e Infrastructure
builder.Services.AddMedicalAppointmentsApplication(builder.Configuration["Booking:TimeZoneId"]);
builder.Services.AddMedicalAppointmentsInfrastructure(builder.Configuration);

// Bus de eventos (Redis Streams): publica los eventos de turnos para otros servicios
builder.Services.AddRedisStreamEventBus(builder.Configuration);

// Health Checks
builder.Services.AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString("MedicalAppointmentsDb") ?? "");

// CORS
builder.Services.AddCityServicesCors(builder.Configuration);

var app = builder.Build();

// Aplica las migraciones pendientes solo si se habilita de forma explícita (Database:MigrateOnStartup),
// p. ej. en desarrollo local. Por defecto el esquema se aplica con `dotnet ef database update`.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var migrationScope = app.Services.CreateScope();
    migrationScope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>().Database.Migrate();
}

// Datos de demostración (centros de salud y médicos). Solo para demo/desarrollo: Seed:DemoData=true.
if (app.Configuration.GetValue<bool>("Seed:DemoData"))
{
    using var seedScope = app.Services.CreateScope();
    var seeded = await DemoDataSeeder.SeedAsync(seedScope.ServiceProvider.GetRequiredService<MedicalAppointmentsDbContext>());
    Log.Information(seeded ? "Datos de demostración cargados" : "Datos de demostración: ya existían centros de salud");
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSerilogRequestLogging();
app.UseHttpsRedirection();
app.UseCors(CorsExtensions.PolicyName);
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

Log.Information("Medical Appointments API iniciando en {Environment}", app.Environment.EnvironmentName);

app.Run();

public partial class Program { }
