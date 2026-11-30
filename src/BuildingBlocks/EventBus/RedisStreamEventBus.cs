using System.Text.Json;
using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>
/// Publica eventos de integración en Redis Streams: un stream por tema (<c>events:&lt;tema&gt;</c>),
/// con <c>XADD</c> y recorte aproximado por longitud.
/// </summary>
public sealed class RedisStreamEventBus : IEventBus
{
    private readonly IConnectionMultiplexer _redis;
    private readonly EventBusOptions _options;
    private readonly ILogger<RedisStreamEventBus> _logger;

    public RedisStreamEventBus(
        IConnectionMultiplexer redis,
        IOptions<EventBusOptions> options,
        ILogger<RedisStreamEventBus> logger)
    {
        _redis = redis;
        _options = options.Value;
        _logger = logger;
    }

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent
    {
        var topic = EventTopicAttribute.For(@event.GetType());

        var entry = new[]
        {
            new NameValueEntry(RedisStreamNames.TypeField, @event.EventType),
            new NameValueEntry(RedisStreamNames.IdField, @event.Id.ToString()),
            new NameValueEntry(RedisStreamNames.OccurredOnField, @event.CreationDate.ToString("O")),
            new NameValueEntry(
                RedisStreamNames.PayloadField,
                JsonSerializer.Serialize(@event, @event.GetType(), EventSerialization.Options))
        };

        try
        {
            var entryId = await _redis.GetDatabase().StreamAddAsync(
                RedisStreamNames.StreamKey(topic),
                entry,
                maxLength: _options.MaxStreamLength,
                useApproximateMaxLength: true);

            _logger.LogInformation(
                "Evento {EventType} {EventId} publicado en {Stream} ({EntryId})",
                @event.EventType, @event.Id, RedisStreamNames.StreamKey(topic), entryId);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            // Mejor esfuerzo: la operación de negocio ya se confirmó y no se puede deshacer.
            // El error queda registrado con el id del evento para poder reconstruirlo.
            _logger.LogError(ex,
                "No se pudo publicar el evento {EventType} {EventId} en {Stream}; se pierde (no hay outbox)",
                @event.EventType, @event.Id, RedisStreamNames.StreamKey(topic));
        }
    }
}
