namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>
/// Marca un comando o consulta de MediatR cuya ejecución debe quedar registrada en la auditoría, sin que el
/// handler haga nada: el comportamiento <see cref="AuditBehavior{TRequest, TResponse}"/> lo registra con su
/// resultado (éxito, fallo o acceso denegado). Para registrar solo en ciertos casos (por ejemplo, cuando un
/// administrador lee datos de otra persona) se usa <see cref="IAuditLog"/> directamente en el handler.
/// </summary>
public interface IAuditedRequest
{
    /// <summary>Qué se hace, en una palabra clave estable (por ejemplo <c>SearchAppointments</c>).</summary>
    string AuditAction { get; }

    /// <summary>Tipo de recurso afectado (por ejemplo <c>Appointment</c>).</summary>
    string AuditResourceType { get; }

    /// <summary>
    /// Id del recurso, si la petición ya lo trae. Si es <c>null</c> y la operación crea algo, se toma el
    /// <c>Id</c> del valor de la respuesta.
    /// </summary>
    string? AuditResourceId => null;

    /// <summary>
    /// Parámetros relevantes (filtros, ids). **Nunca** datos personales, contraseñas ni tokens: el registro
    /// de auditoría se conserva y lo leen administradores.
    /// </summary>
    string? AuditDetails => null;
}
