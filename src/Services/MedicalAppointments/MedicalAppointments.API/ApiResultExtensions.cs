using CityServicesHub.BuildingBlocks.Common.Application;
using Microsoft.AspNetCore.Mvc;

namespace MedicalAppointments.API;

/// <summary>
/// Traduce el <see cref="Error"/> de un <see cref="Result"/> fallido a la respuesta HTTP de los
/// endpoints de administración: no encontrado, conflicto, prohibido o dato inválido.
/// </summary>
public static class ApiResultExtensions
{
    private static readonly HashSet<string> ConflictCodes = new(StringComparer.Ordinal)
    {
        "HealthCenter.CodeExists", "Doctor.LicenseExists", "Schedule.Overlap", "Doctor.HasUpcomingAppointments",
        "Appointment.Conflict", "Appointment.PatientConflict"
    };

    public static IActionResult ToErrorResponse(this ControllerBase controller, Error error)
    {
        var body = new { message = error.Message };

        if (error.Code.EndsWith(".NotFound", StringComparison.Ordinal))
            return controller.NotFound(body);
        if (ConflictCodes.Contains(error.Code))
            return controller.Conflict(body);
        if (error.Code == "Appointment.Forbidden")
            return controller.StatusCode(StatusCodes.Status403Forbidden, body);

        return controller.BadRequest(body);
    }
}
