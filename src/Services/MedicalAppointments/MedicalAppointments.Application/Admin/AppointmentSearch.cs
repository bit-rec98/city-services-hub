using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Behaviors;
using MedicalAppointments.Application.DTOs;
using MedicalAppointments.Application.Mappers;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.Interfaces;

namespace MedicalAppointments.Application.Admin;

/// <summary>Busca turnos de cualquier paciente, con filtros y paginación (personal de salud y administradores).</summary>
public record SearchAppointmentsQuery(
    DateTime? From,
    DateTime? To,
    Guid? DoctorId,
    Guid? HealthCenterId,
    Guid? PatientId,
    AppointmentStatus? Status,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<AppointmentDto>>, IStaffRequest, IAuditedRequest
{
    public string AuditAction => "SearchAppointments";
    public string AuditResourceType => "Appointment";
    public string? AuditDetails => $"from={From:yyyy-MM-dd};to={To:yyyy-MM-dd};doctorId={DoctorId};healthCenterId={HealthCenterId};patientId={PatientId};status={Status};page={Page};pageSize={PageSize}";
}

public class SearchAppointmentsQueryHandler : IQueryHandler<SearchAppointmentsQuery, PagedResult<AppointmentDto>>
{
    public const int MaxPageSize = 100;

    private readonly IAppointmentRepository _appointments;

    public SearchAppointmentsQueryHandler(IAppointmentRepository appointments) => _appointments = appointments;

    public async Task<Result<PagedResult<AppointmentDto>>> Handle(SearchAppointmentsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(request.Page, 1);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        var criteria = new AppointmentSearchCriteria(
            request.From, request.To, request.DoctorId, request.HealthCenterId, request.PatientId, request.Status);

        var (items, total) = await _appointments.SearchAsync(criteria, page, pageSize, cancellationToken);

        return Result.Success(new PagedResult<AppointmentDto>(
            items.Select(AppointmentMapper.ToDto).ToList(), total, page, pageSize));
    }
}
