using CityServicesHub.BuildingBlocks.Common.Application;

namespace MedicalAppointments.Application.Behaviors;

/// <summary>Crea un <see cref="Result"/> fallido del tipo de respuesta que pida el pipeline (con o sin valor).</summary>
internal static class ResultFailure
{
    public static TResponse Create<TResponse>(Error error) where TResponse : Result
    {
        if (typeof(TResponse) == typeof(Result))
            return (TResponse)Result.Failure(error);

        // TResponse es Result<TValue>: construir el fallo tipado con el método genérico Failure<TValue>.
        var valueType = typeof(TResponse).GetGenericArguments()[0];
        var failure = typeof(Result)
            .GetMethods()
            .Single(m => m.Name == nameof(Result.Failure) && m.IsGenericMethodDefinition)
            .MakeGenericMethod(valueType)
            .Invoke(null, new object[] { error })!;

        return (TResponse)failure;
    }
}
