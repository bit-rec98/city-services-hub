using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.IntegrationTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Notifications.IntegrationTests;

/// <summary>
/// Arranca la API real de Notifications (con su consumidor de eventos) contra un PostgreSQL y un Redis
/// desechables. Los eventos se publican con el mismo bus que usa el servicio de turnos.
/// </summary>
public sealed class NotificationsApiFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly RedisFixture _redis = new();
    private WebApplicationFactory<Program>? _factory;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await _redis.InitializeAsync();
        var connectionString = await _postgres.CreateServiceDatabaseAsync(
            "notifications_db", "notifications_user", "it-notifications-pass");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("JwtSettings:SecretKey", TestJwt.SecretKey);
            builder.UseSetting("ConnectionStrings:NotificationsDb", connectionString);
            builder.UseSetting("ConnectionStrings:Redis", _redis.ConnectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("EventBus:PollIntervalMilliseconds", "50");
            builder.UseSetting("EventBus:ClaimIdleSeconds", "1");
        });

        Client = _factory.CreateClient(); // arranca el host, y con él el consumidor
    }

    /// <summary>Publica un evento como lo haría otro servicio.</summary>
    public Task PublishAsync(IntegrationEvent @event) =>
        _factory!.Services.GetRequiredService<IEventBus>().PublishAsync(@event);

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _redis.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
