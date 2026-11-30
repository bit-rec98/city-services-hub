using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>Registro del bus de eventos sobre Redis Streams.</summary>
public static class EventBusServiceCollectionExtensions
{
    /// <summary>
    /// Registra la publicación de eventos (<see cref="IEventBus"/>). Usa la conexión
    /// <c>ConnectionStrings:Redis</c> y la sección <c>EventBus</c>. La conexión es perezosa y
    /// tolera que Redis no esté disponible al arrancar.
    /// </summary>
    public static IServiceCollection AddRedisStreamEventBus(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EventBusOptions>().Bind(configuration.GetSection(EventBusOptions.SectionName));

        services.TryAddSingleton<IConnectionMultiplexer>(_ =>
        {
            var connectionString = configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis no está configurado.");

            var timeout = (configuration.GetSection(EventBusOptions.SectionName).Get<EventBusOptions>() ?? new EventBusOptions())
                .RedisTimeoutMilliseconds;

            var redisOptions = ConfigurationOptions.Parse(connectionString);
            redisOptions.AbortOnConnectFail = false; // reintenta en segundo plano en lugar de fallar al arrancar
            redisOptions.ConnectTimeout = timeout;
            redisOptions.SyncTimeout = timeout;
            redisOptions.AsyncTimeout = timeout;
            return ConnectionMultiplexer.Connect(redisOptions);
        });

        services.TryAddSingleton<IEventBus, RedisStreamEventBus>();
        return services;
    }

    /// <summary>
    /// Registra un manejador para un tipo de evento. Se puede llamar varias veces; combinado con
    /// <see cref="AddRedisStreamEventConsumer"/> hace que el servicio consuma el tema del evento.
    /// </summary>
    public static IServiceCollection AddEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        GetRegistry(services).Add<TEvent, THandler>();
        services.TryAddScoped<THandler>();
        return services;
    }

    /// <summary>
    /// Registra el consumidor en segundo plano de este servicio. <paramref name="consumerGroup"/> es el
    /// nombre del grupo (uno por servicio); puede sustituirse con <c>EventBus:ConsumerGroup</c>.
    /// </summary>
    public static IServiceCollection AddRedisStreamEventConsumer(
        this IServiceCollection services, IConfiguration configuration, string consumerGroup)
    {
        services.AddRedisStreamEventBus(configuration);
        services.PostConfigure<EventBusOptions>(options =>
        {
            if (string.IsNullOrWhiteSpace(options.ConsumerGroup))
                options.ConsumerGroup = consumerGroup;
        });

        services.AddHostedService<RedisStreamConsumer>();
        return services;
    }

    private static EventHandlerRegistry GetRegistry(IServiceCollection services)
    {
        var existing = services
            .FirstOrDefault(d => d.ServiceType == typeof(EventHandlerRegistry))?.ImplementationInstance as EventHandlerRegistry;

        if (existing is not null)
            return existing;

        var registry = new EventHandlerRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
