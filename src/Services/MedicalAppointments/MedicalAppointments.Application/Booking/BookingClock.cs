namespace MedicalAppointments.Application.Booking;

/// <summary>
/// Reloj de la zona horaria del servicio de turnos. Las fechas y horas de los turnos son hora local
/// del centro de salud, mientras que el servidor (y los contenedores) suelen correr en UTC; las reglas
/// de "no en el pasado" y de franjas disponibles deben compararse contra la hora local, no la del servidor.
/// </summary>
public sealed class BookingClock
{
    public const string DefaultTimeZoneId = "America/Argentina/Cordoba";

    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public BookingClock(TimeProvider timeProvider, TimeZoneInfo timeZone)
    {
        _timeProvider = timeProvider;
        _timeZone = timeZone;
    }

    /// <summary>Hora local actual en la zona configurada.</summary>
    public DateTime LocalNow => TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone).DateTime;

    public DateTime Today => LocalNow.Date;

    /// <summary>
    /// Resuelve una zona horaria por su id. Si no existe en el sistema (por ejemplo, una imagen sin datos
    /// de zonas) usa UTC, de modo que el servicio arranca igual.
    /// </summary>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
