using CityServicesHub.BuildingBlocks.EventBus.Abstractions;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;

namespace CityServicesHub.BuildingBlocks.EventBus.Tests;

internal static class TestEvents
{
    public static AppointmentCreatedIntegrationEvent Created(Guid? appointmentId = null) => new()
    {
        AppointmentId = appointmentId ?? Guid.NewGuid(),
        PatientId = Guid.NewGuid(),
        DoctorName = "Dra. García",
        HealthCenterName = "Centro 1",
        ScheduledDate = new DateTime(2026, 12, 15),
        StartTime = "10:30"
    };

    public static AppointmentConfirmedIntegrationEvent Confirmed() => new()
    {
        AppointmentId = Guid.NewGuid(),
        PatientId = Guid.NewGuid(),
        DoctorName = "Dr. Pérez",
        HealthCenterName = "Centro 2",
        ScheduledDate = new DateTime(2026, 12, 16),
        StartTime = "08:00"
    };
}

/// <summary>Evento sin [EventTopic], para comprobar que se rechaza.</summary>
internal sealed record EventWithoutTopic : IntegrationEvent;

/// <summary>
/// Registro compartido de lo que hacen los manejadores de prueba: qué eventos recibieron y cuántas
/// veces, y una función opcional para hacerlos fallar.
/// </summary>
internal sealed class HandlerProbe
{
    private readonly List<AppointmentCreatedIntegrationEvent> _received = new();
    private int _invocations;

    public IReadOnlyList<AppointmentCreatedIntegrationEvent> Received
    {
        get { lock (_received) return _received.ToList(); }
    }

    public int Invocations => Volatile.Read(ref _invocations);

    /// <summary>Recibe el número de invocación (1, 2, …); si lanza, el manejador falla.</summary>
    public Action<int>? Behavior { get; set; }

    public void Handle(AppointmentCreatedIntegrationEvent @event)
    {
        var attempt = Interlocked.Increment(ref _invocations);
        Behavior?.Invoke(attempt);
        lock (_received) _received.Add(@event);
    }
}

internal sealed class ProbeCreatedHandler : IIntegrationEventHandler<AppointmentCreatedIntegrationEvent>
{
    private readonly HandlerProbe _probe;

    public ProbeCreatedHandler(HandlerProbe probe) => _probe = probe;

    public Task HandleAsync(AppointmentCreatedIntegrationEvent @event, CancellationToken cancellationToken = default)
    {
        _probe.Handle(@event);
        return Task.CompletedTask;
    }
}
