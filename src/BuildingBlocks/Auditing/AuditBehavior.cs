using CityServicesHub.BuildingBlocks.Common.Application;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>
/// Registra en la auditoría las peticiones marcadas con <see cref="IAuditedRequest"/>, con su resultado. Debe
/// ser el comportamiento más externo del pipeline (registrarlo primero) para que también queden registrados los
/// accesos que otro comportamiento deniega (rol insuficiente) y los fallos de validación.
///
/// Si el registro falla, la excepción se propaga: la operación no se completa sin dejar rastro.
/// </summary>
public class AuditBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IAuditedRequest, IRequest<TResponse>
    where TResponse : Result
{
    private readonly IAuditLog _auditLog;

    public AuditBehavior(IAuditLog auditLog)
    {
        _auditLog = auditLog;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        TResponse response;
        try
        {
            response = await next();
        }
        catch (Exception ex)
        {
            // Error inesperado: queda registrado como fallo y la excepción sigue su curso.
            await _auditLog.RecordAsync(
                new AuditRecord(request.AuditAction, request.AuditResourceType, request.AuditResourceId,
                    AuditOutcome.Failure, ex.GetType().Name, request.AuditDetails),
                CancellationToken.None);
            throw;
        }

        var outcome = response.IsSuccess ? AuditOutcome.Success : AuditOutcomeFor(response.Error);

        await _auditLog.RecordAsync(
            new AuditRecord(
                request.AuditAction,
                request.AuditResourceType,
                request.AuditResourceId ?? (response.IsSuccess ? IdOf(response) : null),
                outcome,
                response.IsSuccess ? null : response.Error.Code,
                request.AuditDetails),
            cancellationToken);

        return response;
    }

    /// <summary>Un error de permisos se registra como acceso denegado; cualquier otro, como fallo.</summary>
    private static AuditOutcome AuditOutcomeFor(Error error) =>
        error.Code.EndsWith(".Forbidden", StringComparison.Ordinal) || error.Code.EndsWith(".Unauthorized", StringComparison.Ordinal)
            ? AuditOutcome.Denied
            : AuditOutcome.Failure;

    /// <summary>Toma el <c>Id</c> del valor de una respuesta <c>Result&lt;T&gt;</c> (por ejemplo, el del recurso recién creado).</summary>
    private static string? IdOf(TResponse response)
    {
        var value = response.GetType().GetProperty("Value")?.GetValue(response);
        return value?.GetType().GetProperty("Id")?.GetValue(value)?.ToString();
    }
}

public static class AuditBehaviorExtensions
{
    /// <summary>
    /// Registra el comportamiento de auditoría. Llamar **antes** de registrar los demás comportamientos del
    /// pipeline, para que sea el más externo.
    /// </summary>
    public static IServiceCollection AddAuditBehavior(this IServiceCollection services) =>
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditBehavior<,>));
}
