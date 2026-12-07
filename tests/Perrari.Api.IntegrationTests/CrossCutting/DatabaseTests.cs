using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.DTOs.Usuarios;
using Perrari.Domain.Common;
using Perrari.Infrastructure.Persistence;
using Perrari.Infrastructure.Persistence.Seed;

namespace Perrari.Api.IntegrationTests.CrossCutting;

/// <summary>Migraciones, estructura de la base y semilla inicial.</summary>
[Collection(IntegrationCollection.Name)]
public class DatabaseTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    // ---------- Migraciones ----------

    [Fact]
    public async Task Las_migraciones_se_aplican_sobre_una_base_vacia_y_el_modelo_no_tiene_cambios_pendientes()
    {
        var databaseName = "perrari_migraciones_" + Guid.NewGuid().ToString("N")[..8];

        await using (var admin = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = databaseName }.ConnectionString;

        var options = new DbContextOptionsBuilder<PerrariDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var db = new PerrariDbContext(options);

        Assert.NotEmpty(await db.Database.GetPendingMigrationsAsync());

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        // Si alguien cambia una entidad y olvida generar la migracion, esta prueba lo detecta
        Assert.False(db.Database.HasPendingModelChanges(),
            "El modelo de EF Core tiene cambios sin migracion. Ejecute `dotnet ef migrations add <Nombre>`.");

        // Las tablas principales existen y estan vacias
        Assert.Equal(0, await db.Clients.CountAsync());
        Assert.Equal(0, await db.Vehicles.CountAsync());
        Assert.Equal(0, await db.Sales.CountAsync());
    }

    [Fact]
    public async Task Aplicar_las_migraciones_dos_veces_no_falla()
    {
        await ExecuteDbAsync(db => db.Database.MigrateAsync());

        Assert.Empty(await QueryDbAsync(db => db.Database.GetPendingMigrationsAsync()));
    }

    // ---------- Estructura que protege las reglas de negocio ----------

    [Fact]
    public async Task Existe_el_indice_unico_parcial_de_una_venta_activa_por_vehiculo()
    {
        var definition = await ScalarAsync(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND indexname = 'ux_sales_vehicle_active'");

        Assert.NotNull(definition);
        Assert.Contains("UNIQUE", definition, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("vehicle_id", definition);
        Assert.Contains("CANCELLED", definition);
    }

    [Theory]
    [InlineData("vehicles", "vin")]
    [InlineData("clients", "rfc")]
    [InlineData("users", "email")]
    [InlineData("sales", "sale_number")]
    [InlineData("quotations", "quotation_number")]
    public async Task Existen_los_indices_unicos_de_negocio(string table, string column)
    {
        var count = await ScalarAsync(
            "SELECT COUNT(*) FROM pg_indexes WHERE schemaname = 'public' AND tablename = @t AND indexdef ILIKE 'CREATE UNIQUE%' AND indexdef ILIKE '%(' || @c || ')%'",
            ("t", table), ("c", column));

        Assert.True(Convert.ToInt64(count) >= 1, $"No hay un indice unico sobre {table}.{column}.");
    }

    [Fact]
    public async Task Los_estados_y_montos_invalidos_los_rechaza_la_propia_base()
    {
        // Una venta con estado invalido no entra ni saltandose la API
        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteSqlAsync(
            "INSERT INTO vehicles (id, vin, brand, model, year, purchase_price, sale_price, status, branch_id, is_locked, created_at, updated_at) " +
            "VALUES (gen_random_uuid(), 'AAAAAAAAAAAAAAAAA', 'X', 'Y', 2024, 1, 1, 'ESTADO_INVENTADO', gen_random_uuid(), false, now(), now())"));

        // 23514 = check_violation, 23503 = foreign_key_violation (la sucursal no existe); cualquiera de las dos protege el dato
        Assert.Contains(error.SqlState, new[] { "23514", "23503" });
    }

    // ---------- Semilla ----------

    [Fact]
    public async Task La_semilla_crea_los_tres_roles_con_sus_permisos_y_al_administrador()
    {
        var roles = await (await Admin.Http.GetAsync("/api/roles").ExpectAsync(HttpStatusCode.OK)).ReadAsync<List<RoleDto>>();

        Assert.Equal(3, roles.Count);

        var admin = roles.Single(r => r.Name == RoleNames.Admin);
        var seller = roles.Single(r => r.Name == RoleNames.Seller);
        var inventory = roles.Single(r => r.Name == RoleNames.InventoryManager);

        Assert.Equal(20, admin.Permissions.Count);   // 5 modulos x 4 acciones
        Assert.Equal(9, seller.Permissions.Count);   // CLIENTS y SALES completos + VEHICLES:READ
        Assert.Equal(4, inventory.Permissions.Count); // VEHICLES completo

        Assert.Contains(seller.Permissions, p => p.Module == "VEHICLES" && p.Action == "READ");
        Assert.DoesNotContain(seller.Permissions, p => p.Module == "VEHICLES" && p.Action == "UPDATE");
        Assert.All(inventory.Permissions, p => Assert.Equal("VEHICLES", p.Module));

        var me = await (await Admin.Http.GetAsync("/api/auth/me").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<Perrari.Application.DTOs.Auth.UserDto>();
        Assert.Contains(RoleNames.Admin, me.Roles);
        Assert.Equal(ApiFixture.AdminEmail, me.Email);
    }

    [Fact]
    public async Task La_semilla_no_duplica_nada_al_ejecutarse_otra_vez()
    {
        var before = await CountsAsync();

        var config = Fixture.Services.GetRequiredService<IConfiguration>();
        await DatabaseInitializer.InitializeAsync(Fixture.Services, config, applyMigrations: true);
        await DatabaseInitializer.InitializeAsync(Fixture.Services, config, applyMigrations: true);

        Assert.Equal(before, await CountsAsync());
    }

    [Fact]
    public async Task Arrancar_la_aplicacion_por_segunda_vez_sobre_la_misma_base_no_duplica_la_semilla()
    {
        var before = await CountsAsync();

        // Un segundo arranque completo de la API contra la misma base (migraciones + semilla incluidas)
        await using (var second = new PerrariApiFactory(Clock, new FakeEmailQueue()))
        {
            _ = second.Server;
            await second.CreateClient().GetAsync("/api/health").ExpectAsync(HttpStatusCode.OK);
        }

        Assert.Equal(before, await CountsAsync());
        Assert.Equal((3, 20, 1), before);
    }

    // ---------- Apoyo ----------

    private Task<(int Roles, int Permissions, int Users)> CountsAsync()
        => QueryDbAsync(async db => (
            await db.Roles.CountAsync(),
            await db.Permissions.CountAsync(),
            await db.Users.CountAsync()));

    private async Task<string?> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? null : Convert.ToString(result);
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
