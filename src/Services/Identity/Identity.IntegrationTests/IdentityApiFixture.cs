using CityServicesHub.IntegrationTests;
using Identity.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.IntegrationTests;

/// <summary>
/// Arranca la API real de Identity contra un PostgreSQL y un Redis desechables (migraciones al
/// iniciar). El registro usa Redis para los códigos de verificación, así que se prueba con uno real.
/// </summary>
public sealed class IdentityApiFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly RedisFixture _redis = new();
    private WebApplicationFactory<Program>? _factory;

    public HttpClient Client { get; private set; } = null!;

    /// <summary>Contraseña de prueba de las cuentas de demostración (solo existe en las pruebas).</summary>
    public const string DemoUsersPassword = "Demo-Users1!-integration";

    /// <summary>Ejecuta la carga de usuarios de demostración con la contraseña indicada y devuelve cuántos creó.</summary>
    public async Task<int> RunDemoUsersSeedAsync(string? password)
    {
        using var scope = _factory!.Services.CreateScope();
        return await DemoUsersSeeder.SeedAsync(
            scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
            scope.ServiceProvider.GetRequiredService<Identity.Application.Interfaces.IPasswordHasher>(),
            password);
    }

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await _redis.InitializeAsync();
        var connectionString = await _postgres.CreateServiceDatabaseAsync(
            "identity_db", "identity_user", "it-identity-pass");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("JwtSettings:SecretKey", TestJwt.SecretKey);
            builder.UseSetting("ConnectionStrings:IdentityDb", connectionString);
            builder.UseSetting("ConnectionStrings:Redis", _redis.ConnectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("Seed:DemoData", "true");
            builder.UseSetting("Seed:DemoUsersPassword", DemoUsersPassword);
        });

        Client = _factory.CreateClient();
    }

    /// <summary>Ejecuta una acción con el DbContext de la API (para preparar o inspeccionar datos).</summary>
    public async Task<T> WithDbAsync<T>(Func<IdentityDbContext, Task<T>> action)
    {
        using var scope = _factory!.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IdentityDbContext>());
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
    }
}
