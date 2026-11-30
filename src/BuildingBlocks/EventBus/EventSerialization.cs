using System.Text.Json;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>Opciones de serialización JSON del payload de los eventos (camelCase).</summary>
internal static class EventSerialization
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
