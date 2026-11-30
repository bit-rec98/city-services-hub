using MediatR;
using MedicalAppointments.Application.Admin;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Queries;
using MedicalAppointments.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicalAppointments.API.Controllers;

/// <summary>
/// Administración de centros de salud (rol Administrator o SuperAdmin).
/// </summary>
[ApiController]
[Route("api/v1/admin/appointments/health-centers")]
[Authorize(Policy = AppointmentsPolicies.Admin)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public class AdminHealthCentersController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminHealthCentersController(IMediator mediator) => _mediator = mediator;

    /// <summary>Lista todos los centros de salud, incluidos los inactivos.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<HealthCenterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List()
    {
        var result = await _mediator.Send(new GetHealthCentersQuery(ActiveOnly: false));
        return Ok(result.Value);
    }

    /// <summary>Obtiene un centro de salud.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(HealthCenterDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id)
    {
        var result = await _mediator.Send(new GetHealthCenterByIdQuery(id));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    /// <summary>Crea un centro de salud. El código es único.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(HealthCenterDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] HealthCenterRequest request)
    {
        var result = await _mediator.Send(new CreateHealthCenterCommand(
            request.Name, request.Code ?? string.Empty, request.Address, request.City, request.Province,
            request.PhoneNumber, request.Email, request.Latitude, request.Longitude,
            request.Specialties ?? Array.Empty<MedicalSpecialty>()));

        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value)
            : this.ToErrorResponse(result.Error);
    }

    /// <summary>Actualiza los datos de un centro de salud (el código no cambia).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(HealthCenterDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(Guid id, [FromBody] HealthCenterRequest request)
    {
        var result = await _mediator.Send(new UpdateHealthCenterCommand(
            id, request.Name, request.Address, request.City, request.Province,
            request.PhoneNumber, request.Email, request.Latitude, request.Longitude));

        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    /// <summary>Activa un centro de salud.</summary>
    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Activate(Guid id) => await SetActive(id, true);

    /// <summary>Desactiva un centro de salud: deja de admitir reservas nuevas.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(Guid id) => await SetActive(id, false);

    /// <summary>Agrega una especialidad al centro.</summary>
    [HttpPut("{id:guid}/specialties/{specialty:int}")]
    [ProducesResponseType(typeof(HealthCenterDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddSpecialty(Guid id, int specialty) => await ChangeSpecialty(id, specialty, true);

    /// <summary>Quita una especialidad del centro.</summary>
    [HttpDelete("{id:guid}/specialties/{specialty:int}")]
    [ProducesResponseType(typeof(HealthCenterDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveSpecialty(Guid id, int specialty) => await ChangeSpecialty(id, specialty, false);

    private async Task<IActionResult> SetActive(Guid id, bool active)
    {
        var result = await _mediator.Send(new SetHealthCenterActiveCommand(id, active));
        return result.IsSuccess ? NoContent() : this.ToErrorResponse(result.Error);
    }

    private async Task<IActionResult> ChangeSpecialty(Guid id, int specialty, bool add)
    {
        var result = await _mediator.Send(new ChangeHealthCenterSpecialtyCommand(id, (MedicalSpecialty)specialty, add));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }
}

/// <summary>Datos de un centro de salud. <c>Code</c> solo se usa al crear.</summary>
public record HealthCenterRequest(
    string Name,
    string? Code,
    string Address,
    string City,
    string Province,
    string? PhoneNumber,
    string? Email,
    double? Latitude,
    double? Longitude,
    IReadOnlyCollection<MedicalSpecialty>? Specialties);
