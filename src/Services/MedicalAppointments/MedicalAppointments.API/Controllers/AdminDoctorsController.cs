using MediatR;
using MedicalAppointments.Application.Admin;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicalAppointments.API.Controllers;

/// <summary>
/// Administración de médicos, de su asignación a centros y de sus horarios de atención
/// (rol Administrator o SuperAdmin).
/// </summary>
[ApiController]
[Route("api/v1/admin/appointments/doctors")]
[Authorize(Policy = AppointmentsPolicies.Admin)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public class AdminDoctorsController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminDoctorsController(IMediator mediator) => _mediator = mediator;

    /// <summary>Lista los médicos (por defecto incluye los inactivos), con filtros opcionales.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<DoctorDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] int? specialty = null,
        [FromQuery] Guid? healthCenterId = null,
        [FromQuery] bool includeInactive = true)
    {
        var result = await _mediator.Send(new ListDoctorsForAdminQuery(
            specialty.HasValue ? (MedicalSpecialty)specialty : null, healthCenterId, includeInactive));
        return Ok(result.Value);
    }

    /// <summary>Obtiene un médico con sus horarios.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id)
    {
        var result = await _mediator.Send(new GetDoctorByIdQuery(id));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    /// <summary>Da de alta un médico. La matrícula es única.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateDoctorRequest request)
    {
        var result = await _mediator.Send(new CreateDoctorCommand(
            request.FirstName, request.LastName, request.LicenseNumber, request.PrimarySpecialty,
            request.Email, request.PhoneNumber, request.DefaultAppointmentDuration,
            request.HealthCenterIds ?? Array.Empty<Guid>()));

        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value)
            : this.ToErrorResponse(result.Error);
    }

    /// <summary>Actualiza los datos de un médico.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateDoctorRequest request)
    {
        var result = await _mediator.Send(new UpdateDoctorCommand(
            id, request.FirstName, request.LastName, request.LicenseNumber, request.PrimarySpecialty,
            request.Email, request.PhoneNumber, request.DefaultAppointmentDuration));

        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    /// <summary>Activa un médico.</summary>
    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Activate(Guid id) => await SetActive(id, true);

    /// <summary>Desactiva un médico: deja de admitir reservas nuevas.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(Guid id) => await SetActive(id, false);

    /// <summary>Asigna el médico a un centro de salud.</summary>
    [HttpPut("{id:guid}/health-centers/{healthCenterId:guid}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignToHealthCenter(Guid id, Guid healthCenterId) =>
        await ChangeHealthCenter(id, healthCenterId, true);

    /// <summary>
    /// Quita al médico de un centro (y elimina sus horarios allí). No se puede si tiene turnos
    /// pendientes en ese centro.
    /// </summary>
    [HttpDelete("{id:guid}/health-centers/{healthCenterId:guid}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveFromHealthCenter(Guid id, Guid healthCenterId) =>
        await ChangeHealthCenter(id, healthCenterId, false);

    /// <summary>Agrega una especialidad secundaria al médico.</summary>
    [HttpPut("{id:guid}/specialties/{specialty:int}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddSecondarySpecialty(Guid id, int specialty) =>
        await ChangeSpecialty(id, specialty, true);

    /// <summary>Quita una especialidad secundaria del médico.</summary>
    [HttpDelete("{id:guid}/specialties/{specialty:int}")]
    [ProducesResponseType(typeof(DoctorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveSecondarySpecialty(Guid id, int specialty) =>
        await ChangeSpecialty(id, specialty, false);

    /// <summary>Agrega un horario de atención del médico en un centro de salud.</summary>
    [HttpPost("{id:guid}/schedules")]
    [ProducesResponseType(typeof(DoctorScheduleDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddSchedule(Guid id, [FromBody] ScheduleRequest request)
    {
        var result = await _mediator.Send(new AddDoctorScheduleCommand(
            id, request.HealthCenterId, request.DayOfWeek, request.StartTime, request.EndTime, request.MaxAppointmentsPerSlot ?? 1));

        return result.IsSuccess
            ? Created($"{Request.Path}/{result.Value.Id}", result.Value)
            : this.ToErrorResponse(result.Error);
    }

    /// <summary>
    /// Elimina un horario. No se puede si hay turnos pendientes ese día de la semana en ese centro.
    /// </summary>
    [HttpDelete("{id:guid}/schedules/{scheduleId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveSchedule(Guid id, Guid scheduleId)
    {
        var result = await _mediator.Send(new RemoveDoctorScheduleCommand(id, scheduleId));
        return result.IsSuccess ? NoContent() : this.ToErrorResponse(result.Error);
    }

    /// <summary>Activa un horario.</summary>
    [HttpPost("{id:guid}/schedules/{scheduleId:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ActivateSchedule(Guid id, Guid scheduleId) =>
        await SetScheduleActive(id, scheduleId, true);

    /// <summary>Desactiva un horario (misma restricción que eliminarlo).</summary>
    [HttpPost("{id:guid}/schedules/{scheduleId:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeactivateSchedule(Guid id, Guid scheduleId) =>
        await SetScheduleActive(id, scheduleId, false);

    private async Task<IActionResult> SetActive(Guid id, bool active)
    {
        var result = await _mediator.Send(new SetDoctorActiveCommand(id, active));
        return result.IsSuccess ? NoContent() : this.ToErrorResponse(result.Error);
    }

    private async Task<IActionResult> ChangeHealthCenter(Guid id, Guid healthCenterId, bool assign)
    {
        var result = await _mediator.Send(new ChangeDoctorHealthCenterCommand(id, healthCenterId, assign));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    private async Task<IActionResult> ChangeSpecialty(Guid id, int specialty, bool add)
    {
        var result = await _mediator.Send(new ChangeDoctorSpecialtyCommand(id, (MedicalSpecialty)specialty, add));
        return result.IsSuccess ? Ok(result.Value) : this.ToErrorResponse(result.Error);
    }

    private async Task<IActionResult> SetScheduleActive(Guid id, Guid scheduleId, bool active)
    {
        var result = await _mediator.Send(new SetDoctorScheduleActiveCommand(id, scheduleId, active));
        return result.IsSuccess ? NoContent() : this.ToErrorResponse(result.Error);
    }
}

/// <summary>Datos para dar de alta un médico.</summary>
public record CreateDoctorRequest(
    string FirstName,
    string LastName,
    string LicenseNumber,
    MedicalSpecialty PrimarySpecialty,
    string? Email,
    string? PhoneNumber,
    int? DefaultAppointmentDuration,
    IReadOnlyCollection<Guid>? HealthCenterIds);

/// <summary>Datos para actualizar un médico.</summary>
public record UpdateDoctorRequest(
    string FirstName,
    string LastName,
    string LicenseNumber,
    MedicalSpecialty PrimarySpecialty,
    string? Email,
    string? PhoneNumber,
    int DefaultAppointmentDuration);

/// <summary>Horario de atención de un médico.</summary>
public record ScheduleRequest(
    Guid HealthCenterId,
    DayOfWeek DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int? MaxAppointmentsPerSlot);
