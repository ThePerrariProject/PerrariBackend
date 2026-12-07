using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Perrari.Infrastructure.Persistence.Seed;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;

namespace Perrari.Api.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Integracion";
}

/// <summary>
/// Un contenedor de PostgreSQL y una API por ejecucion completa de `dotnet test`.
/// Todas las clases de prueba comparten la coleccion "Integracion" (se ejecutan una tras otra) y cada prueba
/// empieza con la base limpia: ResetAsync borra los datos con Respawn (menos roles y permisos, que son semilla)
/// y vuelve a crear al administrador.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    // Valores sin valor real, generados en cada ejecucion: nada de secretos en el repositorio.
    public const string AdminEmail = "admin@perrari.test";
    public static readonly string AdminPassword = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
    private static readonly string JwtKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private PostgreSqlContainer? _postgres;
    private Respawner? _respawner;

    public TestClock Clock { get; } = new();
    public FakeEmailQueue Emails { get; } = new();
    public PerrariApiFactory Factory { get; private set; } = default!;
    public string ConnectionString { get; private set; } = default!;

    public IServiceProvider Services => Factory.Services;

    public async Task InitializeAsync()
    {
        var image = Environment.GetEnvironmentVariable("PERRARI_TEST_POSTGRES_IMAGE") ?? "postgres:16-alpine";

        _postgres = new PostgreSqlBuilder()
            .WithImage(image)
            .WithDatabase("perrari_tests")
            .WithUsername("perrari")
            .WithPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(12)))
            .Build();

        try
        {
            await _postgres.StartAsync();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "No se pudo iniciar el contenedor de PostgreSQL. Las pruebas de integracion necesitan Docker en ejecucion.", ex);
        }

        ConnectionString = _postgres.GetConnectionString();

        // Program.cs lee configuracion al construir el host, asi que se fija por variables de entorno antes de crearlo.
        Set("ConnectionStrings__DefaultConnection", ConnectionString);
        Set("Jwt__Key", JwtKey);
        Set("Seed__AdminEmail", AdminEmail);
        Set("Seed__AdminUsername", "admin");
        Set("Seed__AdminPassword", AdminPassword);
        Set("Database__ApplyMigrations", "true");
        Set("Email__Provider", "Log");
        Set("Email__FrontendBaseUrl", "http://localhost:3000");
        Set("Inventory__LockMinutes", "30");
        Set("Sales__AnnualInterestRate", "12");
        Set("Sales__QuotationValidDays", "15");

        Factory = new PerrariApiFactory(Clock, Emails);
        _ = Factory.Server; // fuerza el arranque: migraciones + semilla

        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["public"],
            TablesToIgnore =
            [
                new Table("__EFMigrationsHistory"),
                new Table("roles"),
                new Table("permissions"),
                new Table("role_permissions")
            ]
        });
    }

    /// <summary>Deja la base como recien arrancada: sin datos (salvo roles y permisos), con el admin y con el reloj en la hora real.</summary>
    public async Task ResetAsync()
    {
        await using (var connection = new NpgsqlConnection(ConnectionString))
        {
            await connection.OpenAsync();
            await _respawner!.ResetAsync(connection);
        }

        Clock.Reset();
        Emails.Clear();

        await DatabaseInitializer.InitializeAsync(
            Factory.Services,
            Factory.Services.GetRequiredService<IConfiguration>(),
            applyMigrations: false);
    }

    public HttpClient CreateClient() => Factory.CreateClient();

    public async Task DisposeAsync()
    {
        if (Factory is not null)
            await Factory.DisposeAsync();

        if (_postgres is not null)
            await _postgres.DisposeAsync();
    }

    private static void Set(string key, string value) => Environment.SetEnvironmentVariable(key, value);
}
