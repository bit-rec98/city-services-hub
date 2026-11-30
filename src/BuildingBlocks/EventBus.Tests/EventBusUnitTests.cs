using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus.Tests;

/// <summary>Pruebas del bus de eventos que no necesitan Redis ni Docker.</summary>
public class EventBusUnitTests
{
    // ---- temas ----

    [Fact]
    public void EventTopic_IsReadFromTheEventType() =>
        EventTopicAttribute.For(typeof(AppointmentCancelledIntegrationEvent)).Should().Be(Topics.Appointments);

    [Fact]
    public void EventTopic_WhenMissing_Throws()
    {
        var act = () => EventTopicAttribute.For(typeof(EventWithoutTopic));

        act.Should().Throw<InvalidOperationException>().WithMessage("*EventWithoutTopic*");
    }

    [Theory]
    [InlineData(RedisStreamNamesCase.Stream, "events:appointments")]
    [InlineData(RedisStreamNamesCase.Dead, "events:appointments:dead")]
    public void StreamNames_FollowTheTopicConvention(RedisStreamNamesCase which, string expected)
    {
        var key = which == RedisStreamNamesCase.Stream
            ? RedisStreamNames.StreamKey(Topics.Appointments)
            : RedisStreamNames.DeadLetterKey(Topics.Appointments);

        key.ToString().Should().Be(expected);
    }

    public enum RedisStreamNamesCase { Stream, Dead }

    // ---- registro de manejadores ----

    [Fact]
    public void Registry_KeepsHandlersPerEventTypeWithoutDuplicates()
    {
        var registry = new EventHandlerRegistry();
        registry.Add<AppointmentCreatedIntegrationEvent, ProbeCreatedHandler>();
        registry.Add<AppointmentCreatedIntegrationEvent, ProbeCreatedHandler>();

        registry.TryGet(nameof(AppointmentCreatedIntegrationEvent), out var registration).Should().BeTrue();
        registration.HandlerTypes.Should().ContainSingle().Which.Should().Be(typeof(ProbeCreatedHandler));
        registration.Topic.Should().Be(Topics.Appointments);
        registry.Topics.Should().BeEquivalentTo(new[] { Topics.Appointments });
        registry.TryGet("Unknown", out _).Should().BeFalse();
    }

    // ---- registro en DI ----

    private static IConfiguration Config(string? group = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Redis"] = "localhost:1,abortConnect=false",
            ["EventBus:ConsumerGroup"] = group
        })
        .Build();

    [Fact]
    public void AddRedisStreamEventConsumer_RegistersTheConsumerAndUsesTheGivenGroup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new HandlerProbe());
        services.AddEventHandler<AppointmentCreatedIntegrationEvent, ProbeCreatedHandler>();
        services.AddRedisStreamEventConsumer(Config(), consumerGroup: "notifications");
        using var provider = services.BuildServiceProvider();

        provider.GetServices<IHostedService>().Should().ContainSingle(s => s is RedisStreamConsumer);
        provider.GetRequiredService<IOptions<EventBusOptions>>().Value.ConsumerGroup.Should().Be("notifications");
        provider.GetRequiredService<EventHandlerRegistry>().Topics.Should().Contain(Topics.Appointments);
    }

    [Fact]
    public void ConfigurationCanOverrideTheConsumerGroup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRedisStreamEventConsumer(Config(group: "from-config"), consumerGroup: "default-group");
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<EventBusOptions>>().Value.ConsumerGroup.Should().Be("from-config");
    }

    // ---- publicación ----

    private static (RedisStreamEventBus Bus, Mock<IDatabase> Database) BusWithMockedRedis(
        Action<EventBusOptions>? configure = null)
    {
        var database = new Mock<IDatabase>();
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);

        var options = new EventBusOptions();
        configure?.Invoke(options);

        return (new RedisStreamEventBus(redis.Object, Options.Create(options), NullLogger<RedisStreamEventBus>.Instance), database);
    }

    [Fact]
    public async Task Publish_AppendsOneEntryToTheTopicStream_WithTheTrimmingLimit()
    {
        var (bus, database) = BusWithMockedRedis(o => o.MaxStreamLength = 500);
        NameValueEntry[]? captured = null;
        RedisKey? stream = null;
        database
            .Setup(d => d.StreamAddAsync(It.IsAny<RedisKey>(), It.IsAny<NameValueEntry[]>(), It.IsAny<RedisValue?>(),
                It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<CommandFlags>()))
            .Callback((RedisKey key, NameValueEntry[] values, RedisValue? _, int? _, bool _, CommandFlags _) =>
            {
                stream = key;
                captured = values;
            })
            .ReturnsAsync((RedisValue)"1-0");
        var @event = TestEvents.Created();

        await bus.PublishAsync(@event);

        stream.ToString().Should().Be("events:appointments");
        var fields = captured.Should().NotBeNull().And.Subject;
        fields.Single(v => v.Name == RedisStreamNames.TypeField).Value.ToString()
            .Should().Be(nameof(AppointmentCreatedIntegrationEvent));
        fields.Single(v => v.Name == RedisStreamNames.IdField).Value.ToString().Should().Be(@event.Id.ToString());
        fields.Single(v => v.Name == RedisStreamNames.PayloadField).Value.ToString().Should().Contain("Dra. García");
        database.Verify(d => d.StreamAddAsync(It.IsAny<RedisKey>(), It.IsAny<NameValueEntry[]>(), It.IsAny<RedisValue?>(),
            500, true, It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task Publish_WhenRedisFails_DoesNotThrow()
    {
        var (bus, database) = BusWithMockedRedis();
        database
            .Setup(d => d.StreamAddAsync(It.IsAny<RedisKey>(), It.IsAny<NameValueEntry[]>(), It.IsAny<RedisValue?>(),
                It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "sin conexión"));

        var act = () => bus.PublishAsync(TestEvents.Created());

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Publish_WhenTheEventHasNoTopic_Throws()
    {
        var (bus, _) = BusWithMockedRedis();

        var act = () => bus.PublishAsync(new EventWithoutTopic());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
