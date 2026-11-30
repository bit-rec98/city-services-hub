using MedicalAppointments.Domain.Entities;

namespace MedicalAppointments.Application.Booking;

/// <summary>
/// Calcula las franjas libres de un médico en un centro de salud y un día: parte de sus horarios de
/// atención, los divide en franjas de la duración estándar del médico y descarta las que se
/// superponen con turnos no cancelados o que ya pasaron.
/// </summary>
public static class AvailableSlotsCalculator
{
    public static IReadOnlyList<(TimeOnly Start, TimeOnly End)> Calculate(
        Doctor doctor,
        Guid healthCenterId,
        DateTime date,
        IEnumerable<Appointment> doctorAppointmentsThatDay,
        DateTime localNow)
    {
        var duration = doctor.DefaultAppointmentDuration;
        var taken = doctorAppointmentsThatDay
            .Where(a => a.Status != Domain.Enums.AppointmentStatus.Cancelled)
            .Select(a => (a.StartTime, a.EndTime))
            .ToList();

        var slots = new List<(TimeOnly Start, TimeOnly End)>();

        foreach (var schedule in doctor.ActiveSchedulesFor(healthCenterId, date.DayOfWeek).OrderBy(s => s.TimeSlot.StartTime))
        {
            var start = schedule.TimeSlot.StartTime;
            while (true)
            {
                var end = start.AddMinutes(duration);
                if (end <= start || end > schedule.TimeSlot.EndTime) // cruza la medianoche o se pasa del horario
                    break;

                var isFuture = date.Date + start.ToTimeSpan() > localNow;
                var isFree = !taken.Any(t => t.StartTime < end && t.EndTime > start);
                if (isFuture && isFree)
                    slots.Add((start, end));

                start = end;
            }
        }

        return slots;
    }
}
