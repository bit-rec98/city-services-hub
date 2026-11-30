using StackExchange.Redis;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>Nombres de las claves de Redis y de los campos de cada entrada del stream.</summary>
public static class RedisStreamNames
{
    public static RedisKey StreamKey(string topic) => $"events:{topic}";

    public static RedisKey DeadLetterKey(string topic) => $"events:{topic}:dead";

    // Campos de cada entrada
    public const string TypeField = "type";
    public const string IdField = "id";
    public const string OccurredOnField = "occurredOn";
    public const string PayloadField = "payload";

    // Campos adicionales de las entradas fallidas
    public const string ErrorField = "error";
    public const string OriginalEntryIdField = "originalEntryId";
    public const string FailedAtField = "failedAt";
    public const string AttemptsField = "attempts";
}
