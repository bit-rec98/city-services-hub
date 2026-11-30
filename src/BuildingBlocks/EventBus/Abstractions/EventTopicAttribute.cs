using System.Reflection;

namespace CityServicesHub.BuildingBlocks.EventBus.Abstractions;

/// <summary>
/// Declara el tema (topic) de un evento de integración. Cada tema se almacena en su propio
/// stream de Redis (<c>events:&lt;tema&gt;</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class EventTopicAttribute : Attribute
{
    public EventTopicAttribute(string topic)
    {
        if (string.IsNullOrWhiteSpace(topic))
            throw new ArgumentException("El tema del evento no puede estar vacío.", nameof(topic));

        Topic = topic;
    }

    public string Topic { get; }

    /// <summary>Obtiene el tema de un tipo de evento; falla si no está declarado.</summary>
    public static string For(Type eventType)
    {
        var attribute = eventType.GetCustomAttribute<EventTopicAttribute>(inherit: true)
            ?? throw new InvalidOperationException(
                $"El evento {eventType.Name} no declara su tema con [{nameof(EventTopicAttribute)[..^9]}].");

        return attribute.Topic;
    }
}
