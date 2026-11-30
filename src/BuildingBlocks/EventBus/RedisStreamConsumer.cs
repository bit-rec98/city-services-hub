using System.Reflection;
using System.Text.Json;
using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>
/// Servicio en segundo plano que consume los streams de los temas con manejadores registrados,
/// usando un grupo de consumidores propio del servicio.
///
/// Por cada ciclo y tema: (1) reclama mensajes que llevan demasiado tiempo sin confirmarse
/// (<c>XAUTOCLAIM</c>), (2) lee mensajes nuevos (<c>XREADGROUP</c>), (3) invoca los manejadores en
/// un ámbito de DI nuevo y (4) confirma con <c>XACK</c> solo si todos tuvieron éxito. Un mensaje que
/// falla queda pendiente y se reintenta; al superar el máximo de intentos se copia al stream de
/// fallidos y se confirma.
/// </summary>
public sealed class RedisStreamConsumer : BackgroundService
{
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(5);

    private readonly IConnectionMultiplexer _redis;
    private readonly EventHandlerRegistry _registry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EventBusOptions _options;
    private readonly ILogger<RedisStreamConsumer> _logger;

    public RedisStreamConsumer(
        IConnectionMultiplexer redis,
        EventHandlerRegistry registry,
        IServiceScopeFactory scopeFactory,
        IOptions<EventBusOptions> options,
        ILogger<RedisStreamConsumer> logger)
    {
        _redis = redis;
        _registry = registry;
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Devuelve el control al host enseguida: conectar con Redis no debe bloquear el arranque.
        await Task.Yield();

        if (string.IsNullOrWhiteSpace(_options.ConsumerGroup))
            throw new InvalidOperationException($"{EventBusOptions.SectionName}:ConsumerGroup no está configurado.");

        var topics = _registry.Topics;
        if (topics.Count == 0)
        {
            _logger.LogWarning("No hay manejadores de eventos registrados; el consumidor no hace nada.");
            return;
        }

        var consumerName = _options.ConsumerName ?? $"{Environment.MachineName}-{Guid.NewGuid().ToString("N")[..8]}";
        _logger.LogInformation(
            "Consumidor de eventos iniciado: grupo {Group}, consumidor {Consumer}, temas {Topics}",
            _options.ConsumerGroup, consumerName, string.Join(", ", topics));

        var groupsReady = new HashSet<string>();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var db = _redis.GetDatabase();
                var processed = 0;

                foreach (var topic in topics)
                {
                    var stream = RedisStreamNames.StreamKey(topic);
                    await EnsureGroupAsync(db, stream, groupsReady);
                    processed += await ClaimIdleAsync(db, topic, stream, consumerName, stoppingToken);
                    processed += await ReadNewAsync(db, topic, stream, consumerName, stoppingToken);
                }

                if (processed == 0)
                    await Task.Delay(_options.PollIntervalMilliseconds, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error en el consumidor de eventos; se reintenta en {Seconds} s", ErrorBackoff.TotalSeconds);
                groupsReady.Clear();
                try { await Task.Delay(ErrorBackoff, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }

        _logger.LogInformation("Consumidor de eventos detenido.");
    }

    private async Task EnsureGroupAsync(IDatabase db, RedisKey stream, HashSet<string> groupsReady)
    {
        if (groupsReady.Contains(stream.ToString()))
            return;

        try
        {
            // Desde el principio: un servicio nuevo procesa también el historial retenido.
            await db.StreamCreateConsumerGroupAsync(stream, _options.ConsumerGroup, StreamPosition.Beginning, createStream: true);
        }
        catch (RedisServerException ex) when (ex.Message.Contains("BUSYGROUP", StringComparison.Ordinal))
        {
            // El grupo ya existe: es lo normal después del primer arranque.
        }

        groupsReady.Add(stream.ToString());
    }

    private async Task<int> ClaimIdleAsync(
        IDatabase db, string topic, RedisKey stream, string consumerName, CancellationToken cancellationToken)
    {
        var claimed = await db.StreamAutoClaimAsync(
            stream,
            _options.ConsumerGroup,
            consumerName,
            minIdleTimeInMs: (long)TimeSpan.FromSeconds(_options.ClaimIdleSeconds).TotalMilliseconds,
            startAtId: "0-0",
            count: _options.BatchSize);

        foreach (var entry in claimed.ClaimedEntries)
            await ProcessEntryAsync(db, topic, stream, entry, cancellationToken);

        return claimed.ClaimedEntries.Length;
    }

    private async Task<int> ReadNewAsync(
        IDatabase db, string topic, RedisKey stream, string consumerName, CancellationToken cancellationToken)
    {
        var entries = await db.StreamReadGroupAsync(
            stream, _options.ConsumerGroup, consumerName, StreamPosition.NewMessages, _options.BatchSize);

        foreach (var entry in entries)
            await ProcessEntryAsync(db, topic, stream, entry, cancellationToken);

        return entries.Length;
    }

    private async Task ProcessEntryAsync(
        IDatabase db, string topic, RedisKey stream, StreamEntry entry, CancellationToken cancellationToken)
    {
        var fields = entry.Values.ToDictionary(v => (string)v.Name!, v => (string?)v.Value, StringComparer.Ordinal);
        fields.TryGetValue(RedisStreamNames.TypeField, out var eventTypeName);

        // Evento que este servicio no maneja (otro servicio lo consume): se confirma y se ignora.
        if (eventTypeName is null || !_registry.TryGet(eventTypeName, out var registration) || registration.Topic != topic)
        {
            _logger.LogDebug("Evento {EventType} ({EntryId}) sin manejador en este servicio; se confirma", eventTypeName, entry.Id);
            await db.StreamAcknowledgeAsync(stream, _options.ConsumerGroup, entry.Id);
            return;
        }

        try
        {
            var payload = fields.GetValueOrDefault(RedisStreamNames.PayloadField)
                ?? throw new InvalidOperationException("La entrada no tiene payload.");
            var @event = (IntegrationEvent)(JsonSerializer.Deserialize(payload, registration.EventType, EventSerialization.Options)
                ?? throw new InvalidOperationException("El payload no se pudo deserializar."));

            using var scope = _scopeFactory.CreateScope();
            foreach (var handlerType in registration.HandlerTypes)
            {
                var handler = scope.ServiceProvider.GetRequiredService(handlerType);
                await InvokeHandlerAsync(handler, registration.EventType, @event, cancellationToken);
            }

            await db.StreamAcknowledgeAsync(stream, _options.ConsumerGroup, entry.Id);
            _logger.LogInformation("Evento {EventType} {EventId} procesado ({EntryId})", eventTypeName, @event.Id, entry.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // El mensaje queda pendiente y se reclama en el próximo arranque.
        }
        catch (Exception ex)
        {
            await HandleFailureAsync(db, topic, stream, entry, fields, ex);
        }
    }

    private async Task HandleFailureAsync(
        IDatabase db, string topic, RedisKey stream, StreamEntry entry,
        Dictionary<string, string?> fields, Exception error)
    {
        var attempts = await GetDeliveryCountAsync(db, stream, entry.Id);

        if (attempts < _options.MaxDeliveryAttempts)
        {
            _logger.LogWarning(error,
                "Falló el procesamiento de {EventType} ({EntryId}), intento {Attempt} de {Max}; se reintentará",
                fields.GetValueOrDefault(RedisStreamNames.TypeField), entry.Id, attempts, _options.MaxDeliveryAttempts);
            return; // Sin XACK: queda pendiente y se reclama tras ClaimIdleSeconds.
        }

        var dead = entry.Values
            .Concat(new[]
            {
                new NameValueEntry(RedisStreamNames.ErrorField, error.Message),
                new NameValueEntry(RedisStreamNames.OriginalEntryIdField, entry.Id),
                new NameValueEntry(RedisStreamNames.AttemptsField, attempts),
                new NameValueEntry(RedisStreamNames.FailedAtField, DateTime.UtcNow.ToString("O"))
            })
            .ToArray();

        await db.StreamAddAsync(
            RedisStreamNames.DeadLetterKey(topic), dead, maxLength: _options.MaxStreamLength, useApproximateMaxLength: true);
        await db.StreamAcknowledgeAsync(stream, _options.ConsumerGroup, entry.Id);

        _logger.LogError(error,
            "Evento {EventType} ({EntryId}) movido a {DeadLetter} tras {Attempts} intentos",
            fields.GetValueOrDefault(RedisStreamNames.TypeField), entry.Id, RedisStreamNames.DeadLetterKey(topic), attempts);
    }

    private async Task<int> GetDeliveryCountAsync(IDatabase db, RedisKey stream, RedisValue entryId)
    {
        var pending = await db.StreamPendingMessagesAsync(
            stream, _options.ConsumerGroup, count: 1, consumerName: RedisValue.Null, minId: entryId, maxId: entryId);

        return pending.Length == 0 ? 1 : pending[0].DeliveryCount;
    }

    private static Task InvokeHandlerAsync(object handler, Type eventType, IntegrationEvent @event, CancellationToken cancellationToken)
    {
        var method = typeof(IIntegrationEventHandler<>).MakeGenericType(eventType)
            .GetMethod(nameof(IIntegrationEventHandler<IntegrationEvent>.HandleAsync))!;

        try
        {
            return (Task)method.Invoke(handler, new object[] { @event, cancellationToken })!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // Que el error original (no el envoltorio de reflexión) llegue al registro y al stream de fallidos.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
