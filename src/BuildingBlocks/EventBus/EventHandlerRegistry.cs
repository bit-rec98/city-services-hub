using CityServicesHub.BuildingBlocks.EventBus.Abstractions;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>
/// Registro de qué manejadores atienden a cada tipo de evento. Lo llena <c>AddEventHandler</c>
/// al configurar los servicios y lo lee el consumidor.
/// </summary>
public sealed class EventHandlerRegistry
{
    private readonly Dictionary<string, EventRegistration> _registrations = new(StringComparer.Ordinal);

    public sealed record EventRegistration(Type EventType, string Topic, List<Type> HandlerTypes);

    /// <summary>Temas para los que hay al menos un manejador registrado.</summary>
    public IReadOnlyCollection<string> Topics =>
        _registrations.Values.Select(r => r.Topic).Distinct(StringComparer.Ordinal).ToList();

    public void Add<TEvent, THandler>()
        where TEvent : IntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        var eventType = typeof(TEvent);
        if (!_registrations.TryGetValue(eventType.Name, out var registration))
        {
            registration = new EventRegistration(eventType, EventTopicAttribute.For(eventType), new List<Type>());
            _registrations[eventType.Name] = registration;
        }

        if (!registration.HandlerTypes.Contains(typeof(THandler)))
            registration.HandlerTypes.Add(typeof(THandler));
    }

    public bool TryGet(string eventTypeName, out EventRegistration registration) =>
        _registrations.TryGetValue(eventTypeName, out registration!);
}
