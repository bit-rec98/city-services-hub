using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MediatR;
using MedicalAppointments.Application.Admin;
using MedicalAppointments.Application.Commands;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Domain.Enums;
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
    /// Consulta el registro de auditoría (quién accedió a qué, cuándo y con qué resultado). Solo administradores;
    /// la propia consulta queda registrada.
    /// </summary>
    [HttpGet("audit")]
    [Authorize(Policy = AppointmentsPolicies.Admin)]
    [ProducesResponseType(typeof(PagedResult<AuditEntryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAuditLog(
        [FromQuery] Guid? userId = null,
        [FromQuery] string? action = null,
        [FromQuery] string? resourceType = null,
        [FromQuery] string? resourceId = null,
        [FromQuery] AuditOutcome? outcome = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        var result = await _mediator.Send(new GetAuditLogQuery(userId, action, resourceType, resourceId, outcome, from, to, page, pageSize));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    /// <summary>
    /// Busca turnos de cualquier paciente, con filtros y paginación (personal de salud o administrador).
    /// </summary>
    [HttpGet]
    [Authorize(Policy = AppointmentsPolicies.Staff)]
    [ProducesResponseType(typeof(PagedResult<AppointmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Search(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] Guid? doctorId = null,
        [FromQuery] Guid? healthCenterId = null,
        [FromQuery] Guid? patientId = null,
        [FromQuery] AppointmentStatus? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var result = await _mediator.Send(new SearchAppointmentsQuery(from, to, doctorId, healthCenterId, patientId, status, page, pageSize));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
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
