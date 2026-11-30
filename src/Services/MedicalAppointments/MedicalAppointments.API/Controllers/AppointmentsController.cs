using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MedicalAppointments.Application.Commands;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Queries;

namespace MedicalAppointments.API.Controllers;

/// <summary>
/// Controller para gestión de turnos médicos.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class AppointmentsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ILogger<AppointmentsController> _logger;

    public AppointmentsController(IMediator mediator, ILogger<AppointmentsController> logger)
    {
        _mediator = mediator;
        _logger = logger;
    }

    /// <summary>
    /// Crea un nuevo turno médico. El paciente es el usuario autenticado.
    /// </summary>
    [HttpPost]
    [Authorize]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAppointment([FromBody] CreateAppointmentDto request)
    {
        var command = new CreateAppointmentCommand(
            request.PatientId ?? Guid.Empty,
            request.PatientName,
            request.PatientDocumentNumber,
            request.PatientPhoneNumber,
            request.PatientEmail,
            request.DoctorId,
            request.HealthCenterId,
            request.Specialty,
            request.ScheduledDate,
            request.StartTime,
            request.DurationMinutes,
            request.AttentionType,
            request.Reason);

        var result = await _mediator.Send(command);

        if (result.IsFailure)
        {
            return result.Error.Code switch
            {
                "Appointment.Conflict" => Conflict(new { message = result.Error.Message }),
                "Appointment.PatientConflict" => Conflict(new { message = result.Error.Message }),
                _ => BadRequest(new { message = result.Error.Message })
            };
        }

        _logger.LogInformation("Turno creado: {AppointmentId}", result.Value.Id);
        return CreatedAtAction(nameof(GetAppointment), new { id = result.Value.Id }, result.Value);
    }

    /// <summary>
    /// Franjas libres de un médico en un centro de salud y un día.
    /// </summary>
    [HttpGet("available-slots")]
    [Authorize]
    [ProducesResponseType(typeof(IEnumerable<AvailableSlotDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAvailableSlots(
        [FromQuery] Guid doctorId,
        [FromQuery] Guid healthCenterId,
        [FromQuery] DateTime date,
        [FromQuery] int? specialty = null)
    {
        var query = new GetAvailableSlotsQuery(
            doctorId,
            healthCenterId,
            date,
            specialty.HasValue ? (MedicalAppointments.Domain.Enums.MedicalSpecialty)specialty : null);
        var result = await _mediator.Send(query);

        if (result.IsFailure)
            return NotFound(new { message = result.Error.Message });

        return Ok(result.Value);
    }

    /// <summary>
    /// Obtiene un turno por ID (solo su paciente o un administrador).
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAppointment(Guid id)
    {
        var query = new GetAppointmentByIdQuery(id);
        var result = await _mediator.Send(query);

        if (result.IsFailure)
            return NotFound(new { message = result.Error.Message });

        return Ok(result.Value);
    }

    /// <summary>
    /// Obtiene los turnos del usuario autenticado.
    /// </summary>
    [HttpGet("patient/me")]
    [Authorize]
    [ProducesResponseType(typeof(IEnumerable<AppointmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyAppointments([FromQuery] bool upcomingOnly = false)
    {
        var result = await _mediator.Send(new GetPatientAppointmentsQuery(null, upcomingOnly));

        if (result.IsFailure)
            return Forbid();

        return Ok(result.Value);
    }

    /// <summary>
    /// Obtiene los turnos de un paciente (solo el propio paciente o un administrador).
    /// </summary>
    [HttpGet("patient/{patientId:guid}")]
    [Authorize]
    [ProducesResponseType(typeof(IEnumerable<AppointmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetPatientAppointments(
        Guid patientId, 
        [FromQuery] bool upcomingOnly = false)
    {
        var query = new GetPatientAppointmentsQuery(patientId, upcomingOnly);
        var result = await _mediator.Send(query);

        if (result.IsFailure)
            return Forbid();

        return Ok(result.Value);
    }

    /// <summary>
    /// Reprograma un turno (solo su paciente o un administrador). El nuevo horario debe cumplir las
    /// mismas reglas que una reserva.
    /// </summary>
    [HttpPost("{id:guid}/reschedule")]
    [Authorize]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RescheduleAppointment(Guid id, [FromBody] RescheduleAppointmentDto request)
    {
        var command = new RescheduleAppointmentCommand(id, request.NewDate, request.NewStartTime);
        var result = await _mediator.Send(command);

        if (result.IsFailure)
        {
            return result.Error.Code switch
            {
                "Appointment.NotFound" => NotFound(new { message = result.Error.Message }),
                "Appointment.Conflict" => Conflict(new { message = result.Error.Message }),
                "Appointment.PatientConflict" => Conflict(new { message = result.Error.Message }),
                _ => BadRequest(new { message = result.Error.Message })
            };
        }

        _logger.LogInformation("Turno reprogramado: {AppointmentId}", id);
        return Ok(result.Value);
    }

    /// <summary>
    /// Confirma un turno.
    /// </summary>
    [HttpPost("{id:guid}/confirm")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ConfirmAppointment(Guid id)
    {
        var command = new ConfirmAppointmentCommand(id);
        var result = await _mediator.Send(command);

        if (result.IsFailure)
        {
            return result.Error.Code switch
            {
                "Appointment.NotFound" => NotFound(new { message = result.Error.Message }),
                _ => BadRequest(new { message = result.Error.Message })
            };
        }

        return Ok(new { message = "Turno confirmado exitosamente." });
    }

    /// <summary>
    /// Cancela un turno.
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CancelAppointment(Guid id, [FromBody] CancelAppointmentRequest request)
    {
        var command = new CancelAppointmentCommand(id, request.Reason);
        var result = await _mediator.Send(command);

        if (result.IsFailure)
        {
            return result.Error.Code switch
            {
                "Appointment.NotFound" => NotFound(new { message = result.Error.Message }),
                "Appointment.CannotCancel" => BadRequest(new { message = result.Error.Message }),
                _ => BadRequest(new { message = result.Error.Message })
            };
        }

        _logger.LogInformation("Turno cancelado: {AppointmentId}", id);
        return Ok(new { message = "Turno cancelado exitosamente." });
    }
}

/// <summary>
/// Controller para centros de salud.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class HealthCentersController : ControllerBase
{
    private readonly IMediator _mediator;

    public HealthCentersController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Obtiene los centros de salud.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<HealthCenterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHealthCenters(
        [FromQuery] string? city = null,
        [FromQuery] int? specialty = null)
    {
        var query = new GetHealthCentersQuery(
            city, 
            specialty.HasValue ? (MedicalAppointments.Domain.Enums.MedicalSpecialty)specialty : null);
        var result = await _mediator.Send(query);

        return Ok(result.Value);
    }
}

public record CancelAppointmentRequest(string Reason);
