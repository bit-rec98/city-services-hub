using System.Text.Encodings.Web;
using System.Text.Json;

namespace CityServicesHub.BuildingBlocks.EventBus;

/// <summary>
/// Opciones de serialización JSON del payload de los eventos (camelCase). Se usa el escape relajado
/// para que los caracteres no ASCII (tildes) se guarden legibles en Redis; el payload nunca se
/// inserta en HTML, así que no hace falta el escape estricto.
/// </summary>
internal static class EventSerialization
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
