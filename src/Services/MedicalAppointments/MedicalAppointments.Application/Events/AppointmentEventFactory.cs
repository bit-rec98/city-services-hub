using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using MedicalAppointments.Domain.Entities;

namespace MedicalAppointments.Application.Events;

/// <summary>
/// Construye los eventos de integración (contrato público hacia otros servicios) a partir del
/// agregado Appointment. Aísla el modelo de dominio del formato del mensaje.
/// </summary>
public static class AppointmentEventFactory
{
    public static AppointmentCreatedIntegrationEvent Created(Appointment appointment) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm")
    };

    public static AppointmentConfirmedIntegrationEvent Confirmed(Appointment appointment) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm")
    };

    public static AppointmentRescheduledIntegrationEvent Rescheduled(
        Appointment appointment, DateTime previousDate, TimeOnly previousStartTime) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm"),
        PreviousScheduledDate = previousDate.Date,
        PreviousStartTime = previousStartTime.ToString("HH:mm")
    };

    public static AppointmentCompletedIntegrationEvent Completed(Appointment appointment) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm")
    };

    public static AppointmentNoShowIntegrationEvent NoShow(Appointment appointment) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm")
    };

    public static AppointmentCancelledIntegrationEvent Cancelled(Appointment appointment, string reason) => new()
    {
        AppointmentId = appointment.Id,
        PatientId = appointment.PatientId,
        DoctorName = appointment.DoctorName,
        HealthCenterName = appointment.HealthCenterName,
        ScheduledDate = appointment.ScheduledDate.Date,
        StartTime = appointment.StartTime.ToString("HH:mm"),
        Reason = reason
    };
}
