namespace CityServicesHub.BuildingBlocks.EventBus.Abstractions;

/// <summary>
/// Publicación de eventos de integración. La implementación actual usa Redis Streams
/// (ver docs/EVENTS.md y ADR-002). El consumo no se hace con esta interfaz: cada servicio
/// registra manejadores con <c>AddEventHandler</c> y un consumidor en segundo plano los invoca.
/// </summary>
public interface IEventBus
{
    /// <summary>
    /// Publica el evento. La publicación es de mejor esfuerzo: si el broker no está disponible el
    /// error se registra y no se propaga, para no deshacer una operación de negocio ya confirmada
    /// (no hay outbox todavía).
    /// </summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent;
}

/// <summary>
/// Manejador de un evento de integración. Se invoca con semántica de entrega
/// <b>al menos una vez</b>: debe ser idempotente, porque un mismo evento puede entregarse
/// más de una vez (reintentos, reclamo tras una caída).
/// </summary>
public interface IIntegrationEventHandler<in TEvent>
    where TEvent : IntegrationEvent
{
    Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default);
}
