using CityServicesHub.BuildingBlocks.EventBus.Abstractions;

namespace CityServicesHub.BuildingBlocks.EventBus.Contracts;

/// <summary>Temas de eventos conocidos.</summary>
public static class Topics
{
    public const string Appointments = "appointments";
}

/// <summary>
/// Datos comunes de los eventos de turnos médicos. Estos contratos los comparten el productor
/// (Medical Appointments) y los consumidores (por ejemplo Notifications): agregar campos es
/// compatible; cambiar el significado de uno existente exige un tipo de evento nuevo.
/// </summary>
[EventTopic(Topics.Appointments)]
public abstract record AppointmentIntegrationEvent : IntegrationEvent
{
    public required Guid AppointmentId { get; init; }

    /// <summary>Paciente titular del turno (usuario destinatario de las notificaciones).</summary>
    public required Guid PatientId { get; init; }

    public required string DoctorName { get; init; }

    public required string HealthCenterName { get; init; }

    /// <summary>Fecha de calendario del turno (la hora va en <see cref="StartTime"/>).</summary>
    public required DateTime ScheduledDate { get; init; }

    /// <summary>Hora de inicio en formato HH:mm.</summary>
    public required string StartTime { get; init; }
}

/// <summary>Se agendó un turno.</summary>
public sealed record AppointmentCreatedIntegrationEvent : AppointmentIntegrationEvent;

/// <summary>Se confirmó un turno.</summary>
public sealed record AppointmentConfirmedIntegrationEvent : AppointmentIntegrationEvent;

/// <summary>Se canceló un turno.</summary>
public sealed record AppointmentCancelledIntegrationEvent : AppointmentIntegrationEvent
{
    public required string Reason { get; init; }
}
