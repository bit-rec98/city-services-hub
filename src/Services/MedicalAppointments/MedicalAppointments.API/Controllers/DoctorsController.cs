using MediatR;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Queries;
using MedicalAppointments.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicalAppointments.API.Controllers;

/// <summary>
/// Médicos disponibles para reservar turnos.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class DoctorsController : ControllerBase
{
    private readonly IMediator _mediator;

    public DoctorsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Lista los médicos activos, opcionalmente por especialidad y centro de salud.
    /// </summary>
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(IEnumerable<DoctorDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDoctors(
        [FromQuery] int? specialty = null,
        [FromQuery] Guid? healthCenterId = null)
    {
        var query = new GetDoctorsQuery(
            specialty.HasValue ? (MedicalSpecialty)specialty : null,
            healthCenterId);
        var result = await _mediator.Send(query);

        return Ok(result.Value);
    }
}
