using MediatR;
using MedicalAppointments.Application.Commands;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicalAppointments.API.Controllers;

/// <summary>
/// Operaciones del personal sobre los turnos. Todo lo de administración del tema "turnos" cuelga de
/// <c>/api/v1/admin/appointments</c>.
/// </summary>
[ApiController]
[Route("api/v1/admin/appointments")]
public class AdminAppointmentsController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminAppointmentsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Completa la atención de un turno (personal de salud o administrador).
    /// </summary>
    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = AppointmentsPolicies.Staff)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Complete(Guid id, [FromBody] CompleteAppointmentRequest? request)
    {
        var result = await _mediator.Send(new CompleteAppointmentCommand(id, request?.Notes));
        return ToResponse(result, "Turno completado exitosamente.");
    }

    /// <summary>
    /// Marca que el paciente no se presentó (personal de salud o administrador).
    /// </summary>
    [HttpPost("{id:guid}/no-show")]
    [Authorize(Policy = AppointmentsPolicies.Staff)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkNoShow(Guid id)
    {
        var result = await _mediator.Send(new MarkNoShowCommand(id));
        return ToResponse(result, "Ausencia registrada.");
    }

    private IActionResult ToResponse(CityServicesHub.BuildingBlocks.Common.Application.Result result, string successMessage)
    {
        if (result.IsSuccess)
            return Ok(new { message = successMessage });

        return result.Error.Code switch
        {
            "Appointment.NotFound" => NotFound(new { message = result.Error.Message }),
            "Appointment.Forbidden" => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Error.Message }),
            _ => BadRequest(new { message = result.Error.Message })
        };
    }
}

/// <summary>Cuerpo opcional al completar un turno.</summary>
public record CompleteAppointmentRequest(string? Notes);
