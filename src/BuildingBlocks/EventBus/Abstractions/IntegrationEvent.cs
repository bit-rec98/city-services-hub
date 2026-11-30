using System.Text.Json.Serialization;

namespace CityServicesHub.BuildingBlocks.EventBus.Abstractions;

/// <summary>
/// Evento de integración: el mensaje que un servicio publica para que otros reaccionen.
/// Es un contrato público entre servicios. Cada tipo concreto declara su tema con
/// <see cref="EventTopicAttribute"/>. Se serializa como JSON; las propiedades deben poder
/// leerse de vuelta (init o setters públicos).
/// </summary>
public abstract record IntegrationEvent
{
    /// <summary>Identificador único del evento (sirve para trazabilidad y deduplicación).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Momento (UTC) en que se creó el evento.</summary>
    public DateTime CreationDate { get; init; } = DateTime.UtcNow;

    /// <summary>Nombre del tipo del evento; los consumidores lo usan para elegir el manejador.</summary>
    [JsonIgnore]
    public string EventType => GetType().Name;
}
