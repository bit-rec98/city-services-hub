using Testcontainers.Redis;

namespace CityServicesHub.IntegrationTests;

/// <summary>
/// Levanta un Redis desechable en Docker (sin contraseña). La imagen se puede cambiar con la variable
/// de entorno TEST_REDIS_IMAGE (por defecto redis:7-alpine, la misma que docker-compose.yml).
/// </summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private const string DefaultImage = "redis:7-alpine";
    private readonly RedisContainer _container;

    public RedisFixture()
    {
        var image = Environment.GetEnvironmentVariable("TEST_REDIS_IMAGE") ?? DefaultImage;
        _container = new RedisBuilder(image).Build();
    }

    /// <summary>Cadena de conexión <c>host:puerto</c> del contenedor.</summary>
    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        try
        {
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "No se pudo iniciar Redis con Testcontainers. Las pruebas de integración necesitan Docker " +
                "en ejecución y acceso a la imagen (variable TEST_REDIS_IMAGE para cambiarla). " +
                "Para ejecutar solo las pruebas unitarias: dotnet test --filter \"Category!=Integration\".", ex);
        }
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
