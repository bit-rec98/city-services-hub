using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using CityServicesHub.IntegrationTests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus.Tests;

/// <summary>
/// Pruebas del bus sobre un Redis real (Testcontainers): publicación, consumo, reintentos,
/// stream de fallidos, varios grupos y mensajes que el servicio no maneja.
/// </summary>
[Trait("Category", "Integration")]
public class RedisStreamsIntegrationTests : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private const string Stream = "events:appointments";
    private const string DeadStream = "events:appointments:dead";

    private readonly RedisFixture _redis;
    private readonly List<IHost> _hosts = new();
    private ConnectionMultiplexer _admin = null!;
    private IDatabase Db => _admin.GetDatabase();

    public RedisStreamsIntegrationTests(RedisFixture redis) => _redis = redis;

    public async Task InitializeAsync()
    {
        _admin = await ConnectionMultiplexer.ConnectAsync($"{_redis.ConnectionString},allowAdmin=true");
        await _admin.GetServer(_admin.GetEndPoints()[0]).FlushAllDatabasesAsync(); // cada prueba parte de Redis vacío
    }

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }

        await _admin.CloseAsync();
        _admin.Dispose();
    }

    // ---- helpers ----

    /// <summary>Arranca un servicio con el bus y, opcionalmente, un consumidor con su grupo y un manejador de prueba.</summary>
    private async Task<(IHost Host, HandlerProbe Probe)> StartServiceAsync(string? consumerGroup, int maxDeliveryAttempts = 3)
    {
        var probe = new HandlerProbe();
        var host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Redis"] = _redis.ConnectionString,
                ["EventBus:PollIntervalMilliseconds"] = "50",
                ["EventBus:ClaimIdleSeconds"] = "1",
                ["EventBus:MaxDeliveryAttempts"] = maxDeliveryAttempts.ToString()
            }))
            .ConfigureServices((context, services) =>
            {
                services.AddSingleton(probe);
                if (consumerGroup is null)
                {
                    services.AddRedisStreamEventBus(context.Configuration);
                    return;
                }

                services.AddEventHandler<AppointmentCreatedIntegrationEvent, ProbeCreatedHandler>();
                services.AddRedisStreamEventConsumer(context.Configuration, consumerGroup);
            })
            .Build();

        await host.StartAsync();
        _hosts.Add(host);
        return (host, probe);
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition, string because, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(100);
        }

        (await condition()).Should().BeTrue(because);
    }

    private async Task<long> PendingAsync(string group)
    {
        try
        {
            return (await Db.StreamPendingAsync(Stream, group)).PendingMessageCount;
        }
        catch (RedisServerException ex) when (ex.Message.StartsWith("NOGROUP", StringComparison.Ordinal))
        {
            return -1; // el consumidor todavía no creó su grupo: seguir esperando
        }
    }

    // ---- pruebas ----

    [Fact]
    public async Task PublishedEvent_IsDeliveredToTheHandlerWithAllItsData_AndAcknowledged()
    {
        var (host, probe) = await StartServiceAsync("notifications");
        var @event = TestEvents.Created();

        await host.Services.GetRequiredService<IEventBus>().PublishAsync(@event);

        await EventuallyAsync(() => Task.FromResult(probe.Received.Count == 1), "el manejador debía recibir el evento");
        var received = probe.Received.Single();
        received.Should().BeEquivalentTo(@event);
        received.Id.Should().Be(@event.Id);
        received.CreationDate.Should().Be(@event.CreationDate);
        await EventuallyAsync(async () => await PendingAsync("notifications") == 0, "el mensaje debía quedar confirmado");
        (await Db.StreamLengthAsync(DeadStream)).Should().Be(0);
    }

    [Fact]
    public async Task ConsumerStartedAfterPublishing_ProcessesTheRetainedHistory()
    {
        var (publisher, _) = await StartServiceAsync(consumerGroup: null);
        var @event = TestEvents.Created();
        await publisher.Services.GetRequiredService<IEventBus>().PublishAsync(@event);

        var (_, probe) = await StartServiceAsync("late-service");

        await EventuallyAsync(() => Task.FromResult(probe.Received.Count == 1), "un grupo nuevo debía recibir el historial");
        probe.Received.Single().Id.Should().Be(@event.Id);
    }

    [Fact]
    public async Task Handler_ThatFailsTwiceThenSucceeds_IsRetriedUntilItWorks()
    {
        var (host, probe) = await StartServiceAsync("notifications", maxDeliveryAttempts: 5);
        probe.Behavior = attempt =>
        {
            if (attempt <= 2)
                throw new InvalidOperationException($"fallo simulado {attempt}");
        };

        await host.Services.GetRequiredService<IEventBus>().PublishAsync(TestEvents.Created());

        await EventuallyAsync(() => Task.FromResult(probe.Received.Count == 1), "el evento debía procesarse tras los reintentos");
        probe.Invocations.Should().Be(3);
        await EventuallyAsync(async () => await PendingAsync("notifications") == 0, "no debía quedar pendiente");
        (await Db.StreamLengthAsync(DeadStream)).Should().Be(0);
    }

    [Fact]
    public async Task Handler_ThatAlwaysFails_SendsTheEventToTheDeadLetterStreamAfterTheMaximumAttempts()
    {
        var (host, probe) = await StartServiceAsync("notifications", maxDeliveryAttempts: 3);
        probe.Behavior = _ => throw new InvalidOperationException("siempre falla");
        var @event = TestEvents.Created();

        await host.Services.GetRequiredService<IEventBus>().PublishAsync(@event);

        await EventuallyAsync(async () => await Db.StreamLengthAsync(DeadStream) == 1, "el evento debía llegar al stream de fallidos");
        probe.Invocations.Should().Be(3);

        var dead = (await Db.StreamRangeAsync(DeadStream)).Single().Values.ToDictionary(v => (string)v.Name!, v => (string)v.Value!);
        dead[RedisStreamNames.TypeField].Should().Be(nameof(AppointmentCreatedIntegrationEvent));
        dead[RedisStreamNames.IdField].Should().Be(@event.Id.ToString());
        dead[RedisStreamNames.ErrorField].Should().Contain("siempre falla");
        dead[RedisStreamNames.AttemptsField].Should().Be("3");
        dead.Should().ContainKey(RedisStreamNames.OriginalEntryIdField);
        await EventuallyAsync(async () => await PendingAsync("notifications") == 0, "tras el stream de fallidos no debe quedar pendiente");
    }

    [Fact]
    public async Task EachConsumerGroup_ReceivesEveryEvent()
    {
        var (first, firstProbe) = await StartServiceAsync("service-a");
        var (_, secondProbe) = await StartServiceAsync("service-b");

        await first.Services.GetRequiredService<IEventBus>().PublishAsync(TestEvents.Created());

        await EventuallyAsync(
            () => Task.FromResult(firstProbe.Received.Count == 1 && secondProbe.Received.Count == 1),
            "ambos servicios debían recibir el evento");
    }

    [Fact]
    public async Task EventWithoutAHandlerInThisService_IsIgnoredAndAcknowledged()
    {
        var (host, probe) = await StartServiceAsync("notifications");

        // El servicio solo maneja AppointmentCreated; este evento es del mismo tema pero de otro tipo.
        await host.Services.GetRequiredService<IEventBus>().PublishAsync(TestEvents.Confirmed());

        await EventuallyAsync(async () => await Db.StreamLengthAsync(Stream) == 1 && await PendingAsync("notifications") == 0,
            "el evento sin manejador debía confirmarse");
        probe.Invocations.Should().Be(0);
        (await Db.StreamLengthAsync(DeadStream)).Should().Be(0);
    }

    [Fact]
    public async Task EventsAreProcessedInPublicationOrder()
    {
        var (host, probe) = await StartServiceAsync("notifications");
        var events = Enumerable.Range(0, 5).Select(_ => TestEvents.Created()).ToList();

        foreach (var @event in events)
            await host.Services.GetRequiredService<IEventBus>().PublishAsync(@event);

        await EventuallyAsync(() => Task.FromResult(probe.Received.Count == 5), "debían procesarse los cinco eventos");
        probe.Received.Select(e => e.Id).Should().Equal(events.Select(e => e.Id));
    }
}
