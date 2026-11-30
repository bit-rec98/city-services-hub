using CityServicesHub.BuildingBlocks.Common.Application;
using CityServicesHub.BuildingBlocks.Common.Interfaces;
using MediatR;
using MedicalAppointments.Application.Security;

namespace MedicalAppointments.Application.Behaviors;

/// <summary>Marca un comando o consulta que solo pueden ejecutar los administradores del tema "turnos".</summary>
public interface IAdministratorRequest
{
}

/// <summary>Marca un comando o consulta que puede ejecutar el personal (administradores y trabajadores de salud).</summary>
public interface IStaffRequest
{
}

/// <summary>
/// Comprueba los roles del usuario antes de ejecutar los comandos y consultas de administración. Es la
/// defensa en profundidad de las políticas de autorización de la API: aunque un handler se invoque desde
/// otro lugar, el rol se verifica igual.
/// </summary>
public class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    private readonly ICurrentUserService _currentUser;

    public AuthorizationBehavior(ICurrentUserService currentUser)
    {
        _currentUser = currentUser;
    }

    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is IAdministratorRequest && !(_currentUser.IsAuthenticated && AppointmentAccess.IsAdministrator(_currentUser)))
            return Task.FromResult(ResultFailure.Create<TResponse>(AppointmentAccess.AdministratorForbidden));

        if (request is IStaffRequest && !AppointmentAccess.IsStaff(_currentUser))
            return Task.FromResult(ResultFailure.Create<TResponse>(AppointmentAccess.StaffForbidden));

        return next();
    }
}
