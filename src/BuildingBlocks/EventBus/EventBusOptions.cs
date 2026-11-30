namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>
/// Configuración del bus de eventos (sección <c>EventBus</c>). La conexión a Redis se toma de
/// <c>ConnectionStrings:Redis</c>.
/// </summary>
public sealed class EventBusOptions
{
    public const string SectionName = "EventBus";

    /// <summary>
    /// Grupo de consumidores de este servicio (por ejemplo <c>notifications</c>). Cada servicio
    /// usa el suyo y recibe todos los eventos; las instancias de un mismo servicio se reparten el trabajo.
    /// </summary>
    public string ConsumerGroup { get; set; } = string.Empty;

    /// <summary>Nombre de esta instancia dentro del grupo; por defecto, uno único por proceso.</summary>
    public string? ConsumerName { get; set; }

    /// <summary>Longitud máxima aproximada de cada stream; los más antiguos se descartan.</summary>
    public int MaxStreamLength { get; set; } = 10_000;

    /// <summary>Mensajes que se leen por ciclo y por stream.</summary>
    public int BatchSize { get; set; } = 10;

    /// <summary>Espera entre ciclos cuando no hay mensajes.</summary>
    public int PollIntervalMilliseconds { get; set; } = 1_000;

    /// <summary>Un mensaje sin confirmar durante este tiempo se reclama y se reintenta.</summary>
    public int ClaimIdleSeconds { get; set; } = 30;

    /// <summary>
    /// Tiempo máximo de espera de cada operación y de la conexión con Redis. Acota cuánto se retrasa
    /// una petición HTTP que publica un evento cuando Redis no responde.
    /// </summary>
    public int RedisTimeoutMilliseconds { get; set; } = 2_000;

    /// <summary>Intentos de entrega antes de mover el mensaje al stream de fallidos.</summary>
    public int MaxDeliveryAttempts { get; set; } = 5;
}
