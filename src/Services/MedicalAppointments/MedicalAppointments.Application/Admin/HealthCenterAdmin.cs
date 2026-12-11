using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Behaviors;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.Interfaces;

namespace MedicalAppointments.Application.Admin;

// ---- comandos y consultas ----

/// <summary>Crea un centro de salud. El código es único.</summary>
public record CreateHealthCenterCommand(
    string Name,
    string Code,
    string Address,
    string City,
    string Province,
    string? PhoneNumber,
    string? Email,
    double? Latitude,
    double? Longitude,
    IReadOnlyCollection<MedicalSpecialty> Specialties) : ICommand<HealthCenterDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "CreateHealthCenter";
    public string AuditResourceType => "HealthCenter";
    public string? AuditDetails => $"code={Code}";
}

/// <summary>Actualiza los datos de un centro de salud (el código no cambia).</summary>
public record UpdateHealthCenterCommand(
    Guid HealthCenterId,
    string Name,
    string Address,
    string City,
    string Province,
    string? PhoneNumber,
    string? Email,
    double? Latitude,
    double? Longitude) : ICommand<HealthCenterDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => "UpdateHealthCenter";
    public string AuditResourceType => "HealthCenter";
    public string? AuditResourceId => HealthCenterId.ToString();
}

/// <summary>Activa o desactiva un centro de salud. Uno inactivo no admite reservas nuevas.</summary>
public record SetHealthCenterActiveCommand(Guid HealthCenterId, bool Active) : ICommand, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Active ? "ActivateHealthCenter" : "DeactivateHealthCenter";
    public string AuditResourceType => "HealthCenter";
    public string? AuditResourceId => HealthCenterId.ToString();
}

/// <summary>Agrega o quita una especialidad que ofrece el centro.</summary>
public record ChangeHealthCenterSpecialtyCommand(Guid HealthCenterId, MedicalSpecialty Specialty, bool Add)
    : ICommand<HealthCenterDto>, IAdministratorRequest, IAuditedRequest
{
    public string AuditAction => Add ? "AddHealthCenterSpecialty" : "RemoveHealthCenterSpecialty";
    public string AuditResourceType => "HealthCenter";
    public string? AuditResourceId => HealthCenterId.ToString();
    public string? AuditDetails => $"specialty={Specialty}";
}

public record GetHealthCenterByIdQuery(Guid HealthCenterId) : IQuery<HealthCenterDto>, IAdministratorRequest;

// ---- handlers ----

public class CreateHealthCenterCommandHandler : ICommandHandler<CreateHealthCenterCommand, HealthCenterDto>
{
    private readonly IHealthCenterRepository _repository;

    public CreateHealthCenterCommandHandler(IHealthCenterRepository repository) => _repository = repository;

    public async Task<Result<HealthCenterDto>> Handle(CreateHealthCenterCommand request, CancellationToken cancellationToken)
    {
        if (await _repository.GetByCodeAsync(request.Code, cancellationToken) is not null)
            return Result.Failure<HealthCenterDto>(AdminErrors.HealthCenterCodeExists);

        var center = HealthCenter.Create(request.Name, request.Code, request.Address, request.City, request.Province);
        center.UpdateInfo(request.Name, request.Address, request.City, request.Province, request.PhoneNumber, request.Email);
        if (request.Latitude.HasValue && request.Longitude.HasValue)
            center.SetLocation(request.Latitude.Value, request.Longitude.Value);
        foreach (var specialty in request.Specialties.Distinct())
            center.AddSpecialty(specialty);

        await _repository.AddAsync(center, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(center));
    }
}

public class UpdateHealthCenterCommandHandler : ICommandHandler<UpdateHealthCenterCommand, HealthCenterDto>
{
    private readonly IHealthCenterRepository _repository;

    public UpdateHealthCenterCommandHandler(IHealthCenterRepository repository) => _repository = repository;

    public async Task<Result<HealthCenterDto>> Handle(UpdateHealthCenterCommand request, CancellationToken cancellationToken)
    {
        var center = await _repository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        if (center is null)
            return Result.Failure<HealthCenterDto>(AdminErrors.HealthCenterNotFound);

        center.UpdateInfo(request.Name, request.Address, request.City, request.Province, request.PhoneNumber, request.Email);
        if (request.Latitude.HasValue && request.Longitude.HasValue)
            center.SetLocation(request.Latitude.Value, request.Longitude.Value);

        await _repository.UpdateAsync(center, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(center));
    }
}

public class SetHealthCenterActiveCommandHandler : ICommandHandler<SetHealthCenterActiveCommand>
{
    private readonly IHealthCenterRepository _repository;

    public SetHealthCenterActiveCommandHandler(IHealthCenterRepository repository) => _repository = repository;

    public async Task<Result> Handle(SetHealthCenterActiveCommand request, CancellationToken cancellationToken)
    {
        var center = await _repository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        if (center is null)
            return Result.Failure(AdminErrors.HealthCenterNotFound);

        if (request.Active)
            center.Activate();
        else
            center.Deactivate();

        await _repository.UpdateAsync(center, cancellationToken);
        return Result.Success();
    }
}

public class ChangeHealthCenterSpecialtyCommandHandler : ICommandHandler<ChangeHealthCenterSpecialtyCommand, HealthCenterDto>
{
    private readonly IHealthCenterRepository _repository;

    public ChangeHealthCenterSpecialtyCommandHandler(IHealthCenterRepository repository) => _repository = repository;

    public async Task<Result<HealthCenterDto>> Handle(ChangeHealthCenterSpecialtyCommand request, CancellationToken cancellationToken)
    {
        var center = await _repository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        if (center is null)
            return Result.Failure<HealthCenterDto>(AdminErrors.HealthCenterNotFound);

        if (request.Add)
            center.AddSpecialty(request.Specialty);
        else
            center.RemoveSpecialty(request.Specialty);

        await _repository.UpdateAsync(center, cancellationToken);
        return Result.Success(AppointmentMapper.ToDto(center));
    }
}

public class GetHealthCenterByIdQueryHandler : IQueryHandler<GetHealthCenterByIdQuery, HealthCenterDto>
{
    private readonly IHealthCenterRepository _repository;

    public GetHealthCenterByIdQueryHandler(IHealthCenterRepository repository) => _repository = repository;

    public async Task<Result<HealthCenterDto>> Handle(GetHealthCenterByIdQuery request, CancellationToken cancellationToken)
    {
        var center = await _repository.GetByIdAsync(request.HealthCenterId, cancellationToken);
        return center is null
            ? Result.Failure<HealthCenterDto>(AdminErrors.HealthCenterNotFound)
            : Result.Success(AppointmentMapper.ToDto(center));
    }
}
