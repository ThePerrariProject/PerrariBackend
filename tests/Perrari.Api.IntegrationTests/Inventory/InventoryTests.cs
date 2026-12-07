using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Inventarios;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Api.IntegrationTests.Inventory;

[Collection(IntegrationCollection.Name)]
public class InventoryTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    // ---------- Alta y VIN ----------

    [Fact]
    public async Task Crear_vehiculo_normaliza_el_VIN_y_registra_el_movimiento_de_entrada()
    {
        var manager = await NewInventoryManagerAsync();
        var branch = await Builders.CreateBranchAsync(manager);
        var vin = Builders.NewVin();

        var response = await manager.Http
            .PostJsonAsync("/api/vehicles", new CreateVehicleDto($" {vin.ToLowerInvariant()} ", "Ferrari", "Roma", 2024, "Rojo", 80_000m, 100_000m, null, branch.Id))
            .ExpectAsync(HttpStatusCode.Created);
        var vehicle = await response.ReadAsync<VehicleDetailDto>();

        Assert.Equal(vin, vehicle.Vin);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
        Assert.False(vehicle.IsLocked);
        Assert.Equal(branch.Id, vehicle.BranchId);

        var movements = await GetMovementsAsync(manager, vehicle.Id);
        var entry = Assert.Single(movements.Items);
        Assert.Equal(MovementTypes.Entry, entry.MovementType);
        Assert.Equal(branch.Id, entry.DestinationBranchId);
    }

    [Fact]
    public async Task VIN_duplicado_responde_409()
    {
        var branch = await Builders.CreateBranchAsync(Admin);
        var first = await Builders.CreateVehicleAsync(Admin, branch.Id);

        await Admin.Http
            .PostJsonAsync("/api/vehicles", new CreateVehicleDto(first.Vin.ToLowerInvariant(), "Ferrari", "F8", 2023, null, 50_000m, 70_000m, null, branch.Id))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Crear_vehiculo_con_datos_invalidos_responde_400()
    {
        var branch = await Builders.CreateBranchAsync(Admin);

        var response = await Admin.Http
            .PostJsonAsync("/api/vehicles", new CreateVehicleDto("CORTO", "", "", 1900, null, 0m, 0m, null, branch.Id))
            .ExpectAsync(HttpStatusCode.BadRequest);

        var problem = await response.ReadProblemAsync();
        Assert.True(problem.HasErrorFor("Vin"));
        Assert.True(problem.HasErrorFor("Brand"));
        Assert.True(problem.HasErrorFor("Model"));
        Assert.True(problem.HasErrorFor("Year"));
    }

    [Fact]
    public async Task Crear_vehiculo_en_una_sucursal_inexistente_responde_404()
    {
        await Admin.Http
            .PostJsonAsync("/api/vehicles", new CreateVehicleDto(Builders.NewVin(), "Ferrari", "Roma", 2024, null, 80_000m, 100_000m, null, Guid.NewGuid()))
            .ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cambiar_el_estado_valida_los_valores_permitidos()
    {
        var branch = await Builders.CreateBranchAsync(Admin);
        var vehicle = await Builders.CreateVehicleAsync(Admin, branch.Id);

        var ok = await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.InMaintenance))
            .ExpectAsync(HttpStatusCode.OK);
        Assert.Equal("IN_MAINTENANCE", (await ok.ReadAsync<VehicleDetailDto>()).Status);

        // SOLD no se pone a mano y el nombre mal escrito tampoco existe
        await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto("SOLD")).ExpectAsync(HttpStatusCode.BadRequest);
        await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto("IN_MANTEINANCE")).ExpectAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Un_vehiculo_en_mantenimiento_no_se_puede_apartar()
    {
        var seller = await NewSellerAsync();
        var branch = await Builders.CreateBranchAsync(Admin);
        var vehicle = await Builders.CreateVehicleAsync(Admin, branch.Id);
        await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.InMaintenance))
            .ExpectAsync(HttpStatusCode.OK);

        await seller.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock").ExpectAsync(HttpStatusCode.Conflict);
    }

    // ---------- Apartado ----------

    [Fact]
    public async Task Apartar_un_vehiculo_lo_marca_con_el_usuario_y_la_vigencia()
    {
        var seller = await NewSellerAsync();
        var branch = await Builders.CreateBranchAsync(Admin);
        var vehicle = await Builders.CreateVehicleAsync(Admin, branch.Id);

        var locked = await Builders.LockVehicleAsync(seller, vehicle.Id);

        Assert.True(locked.IsLocked);
        Assert.Equal(seller.Id, locked.LockedByUserId);
        Assert.NotNull(locked.LockedAt);
        Assert.NotNull(locked.LockedUntil);
        Assert.Equal(TimeSpan.FromMinutes(30), locked.LockedUntil!.Value - locked.LockedAt!.Value);
    }

    [Fact]
    public async Task Un_segundo_usuario_no_puede_apartar_un_vehiculo_ya_apartado()
    {
        var a = await NewSellerAsync();
        var b = await NewSellerAsync();
        var vehicle = await NewVehicleAsync();

        await Builders.LockVehicleAsync(a, vehicle.Id);

        await b.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock").ExpectAsync(HttpStatusCode.Conflict);

        // Quien lo aparto puede renovarlo
        await a.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Solo_quien_aparto_puede_liberar_y_despues_otro_puede_apartar()
    {
        var a = await NewSellerAsync();
        var b = await NewSellerAsync();
        var vehicle = await NewVehicleAsync();
        await Builders.LockVehicleAsync(a, vehicle.Id);

        await b.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/unlock").ExpectAsync(HttpStatusCode.Conflict);

        await a.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/unlock").ExpectAsync(HttpStatusCode.NoContent);
        Assert.False((await Builders.GetVehicleAsync(Admin, vehicle.Id)).IsLocked);

        await Builders.LockVehicleAsync(b, vehicle.Id);
    }

    [Fact]
    public async Task Liberar_un_vehiculo_sin_apartado_no_falla()
    {
        var seller = await NewSellerAsync();
        var vehicle = await NewVehicleAsync();

        await seller.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/unlock").ExpectAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Liberacion_forzada_solo_con_permiso_de_inventario_y_libera_el_apartado_ajeno()
    {
        var seller = await NewSellerAsync();
        var manager = await NewInventoryManagerAsync();
        var vehicle = await NewVehicleAsync();
        await Builders.LockVehicleAsync(seller, vehicle.Id);

        // Un vendedor no tiene VEHICLES:UPDATE
        await seller.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/force-unlock").ExpectAsync(HttpStatusCode.Forbidden);

        await manager.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/force-unlock").ExpectAsync(HttpStatusCode.NoContent);

        var after = await Builders.GetVehicleAsync(Admin, vehicle.Id);
        Assert.False(after.IsLocked);
        Assert.Null(after.LockedByUserId);

        await manager.Http.PostEmptyAsync($"/api/vehicles/{Guid.NewGuid()}/force-unlock").ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Un_encargado_de_inventario_no_puede_apartar_porque_no_vende()
    {
        var manager = await NewInventoryManagerAsync();
        var vehicle = await NewVehicleAsync();

        await manager.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock").ExpectAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Apartado_concurrente_solo_lo_gana_uno()
    {
        var a = await NewSellerAsync();
        var b = await NewSellerAsync();

        // Se repite para detectar carreras: en cada vuelta debe haber exactamente un ganador.
        for (var round = 0; round < 5; round++)
        {
            var vehicle = await NewVehicleAsync();

            var responses = await Task.WhenAll(
                a.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock"),
                b.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock"));

            var codes = responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();
            Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, codes);

            var winner = responses[0].StatusCode == HttpStatusCode.OK ? a : b;
            Assert.Equal(winner.Id, (await Builders.GetVehicleAsync(Admin, vehicle.Id)).LockedByUserId);
        }
    }

    [Fact]
    public async Task El_apartado_vence_a_los_30_minutos_y_otro_usuario_puede_tomarlo()
    {
        var a = await NewSellerAsync();
        var b = await NewSellerAsync();
        var vehicle = await NewVehicleAsync();
        await Builders.LockVehicleAsync(a, vehicle.Id);

        Clock.Advance(TimeSpan.FromMinutes(29));
        await b.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/lock").ExpectAsync(HttpStatusCode.Conflict);

        Clock.Advance(TimeSpan.FromMinutes(2));

        // Vencido: ya no se muestra como apartado y otro lo puede tomar
        Assert.False((await Builders.GetVehicleAsync(Admin, vehicle.Id)).IsLocked);
        var taken = await Builders.LockVehicleAsync(b, vehicle.Id);
        Assert.Equal(b.Id, taken.LockedByUserId);
    }

    [Fact]
    public async Task No_se_puede_cambiar_ni_trasladar_un_vehiculo_apartado_por_otro()
    {
        var seller = await NewSellerAsync();
        var manager = await NewInventoryManagerAsync();
        var vehicle = await NewVehicleAsync();
        var other = await Builders.CreateBranchAsync(Admin);
        await Builders.LockVehicleAsync(seller, vehicle.Id);

        await manager.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.InMaintenance))
            .ExpectAsync(HttpStatusCode.Conflict);
        await manager.Http.PostJsonAsync($"/api/vehicles/{vehicle.Id}/transfer", new TransferVehicleDto(other.Id))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    // ---------- Traslados ----------

    [Fact]
    public async Task Trasladar_cambia_la_sucursal_y_deja_el_movimiento_en_el_historial()
    {
        var manager = await NewInventoryManagerAsync();
        var origin = await Builders.CreateBranchAsync(manager, "Origen");
        var destination = await Builders.CreateBranchAsync(manager, "Destino");
        var vehicle = await Builders.CreateVehicleAsync(manager, origin.Id);

        var moved = await (await manager.Http.PostJsonAsync($"/api/vehicles/{vehicle.Id}/transfer", new TransferVehicleDto(destination.Id))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<VehicleDetailDto>();

        Assert.Equal(destination.Id, moved.BranchId);
        Assert.Equal("Destino", moved.BranchName);

        var history = await GetMovementsAsync(manager, vehicle.Id);
        Assert.Equal(2, history.TotalCount);

        var transfer = Assert.Single(history.Items, m => m.MovementType == MovementTypes.Transfer);
        Assert.Equal(origin.Id, transfer.OriginBranchId);
        Assert.Equal(destination.Id, transfer.DestinationBranchId);
        Assert.Equal(manager.Id, transfer.UserId);
        Assert.Contains(history.Items, m => m.MovementType == MovementTypes.Entry);
    }

    [Fact]
    public async Task Trasladar_a_una_sucursal_inexistente_responde_404()
    {
        var vehicle = await NewVehicleAsync();

        await Admin.Http.PostJsonAsync($"/api/vehicles/{vehicle.Id}/transfer", new TransferVehicleDto(Guid.NewGuid()))
            .ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Un_vehiculo_dado_de_baja_no_se_puede_trasladar()
    {
        var vehicle = await NewVehicleAsync();
        var other = await Builders.CreateBranchAsync(Admin);
        await Admin.Http.PutJsonAsync($"/api/vehicles/{vehicle.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.Decommissioned))
            .ExpectAsync(HttpStatusCode.OK);

        await Admin.Http.PostJsonAsync($"/api/vehicles/{vehicle.Id}/transfer", new TransferVehicleDto(other.Id))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);
    }

    // ---------- Vehiculo vendido ----------

    [Fact]
    public async Task Un_vehiculo_vendido_no_se_puede_editar_ni_cambiar_de_estado_ni_trasladar()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);
        await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Cash);

        var sold = await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id);
        Assert.Equal(VehicleStatuses.Sold, sold.Status);

        await Admin.Http
            .PutJsonAsync($"/api/vehicles/{sold.Id}", new UpdateVehicleDto("Ferrari", "Otro", 2024, "Azul", 120_000m, null))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);
        await Admin.Http.PutJsonAsync($"/api/vehicles/{sold.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.Available))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);
        await Admin.Http.PostJsonAsync($"/api/vehicles/{sold.Id}/transfer", new TransferVehicleDto(scenario.Branch.Id))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);
    }

    // ---------- Listado y sucursales ----------

    [Fact]
    public async Task Listado_filtra_por_texto_estado_y_sucursal_y_pagina()
    {
        var branchA = await Builders.CreateBranchAsync(Admin, "Sucursal A");
        var branchB = await Builders.CreateBranchAsync(Admin, "Sucursal B");
        var roma = await Builders.CreateVehicleAsync(Admin, branchA.Id, model: "Roma");
        await Builders.CreateVehicleAsync(Admin, branchA.Id, model: "Portofino");
        var inB = await Builders.CreateVehicleAsync(Admin, branchB.Id, model: "SF90");
        await Admin.Http.PutJsonAsync($"/api/vehicles/{inB.Id}/status", new ChangeVehicleStatusDto(VehicleStatuses.InMaintenance))
            .ExpectAsync(HttpStatusCode.OK);

        Assert.Equal(roma.Id, Assert.Single((await ListAsync("search=roma")).Items).Id);
        Assert.Equal(inB.Id, Assert.Single((await ListAsync("status=IN_MAINTENANCE")).Items).Id);
        Assert.Equal(2, (await ListAsync($"branchId={branchA.Id}")).TotalCount);

        var page = await ListAsync("page=2&pageSize=2");
        Assert.Equal(3, page.TotalCount);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task Las_sucursales_se_crean_editan_y_cuentan_sus_vehiculos()
    {
        var branch = await Builders.CreateBranchAsync(Admin, "Centro");
        await Builders.CreateVehicleAsync(Admin, branch.Id);

        var updated = await (await Admin.Http.PutJsonAsync($"/api/branches/{branch.Id}", new BranchInputDto("Centro Historico", "Calle 5", "5511111111"))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<BranchDto>();

        Assert.Equal("Centro Historico", updated.Name);
        Assert.Equal(1, updated.VehicleCount);

        var list = await (await Admin.Http.GetAsync("/api/branches").ExpectAsync(HttpStatusCode.OK)).ReadAsync<List<BranchDto>>();
        Assert.Contains(list, b => b.Id == branch.Id);

        await Admin.Http.PostJsonAsync("/api/branches", new BranchInputDto("", null, null)).ExpectAsync(HttpStatusCode.BadRequest);
    }

    // ---------- Apoyo ----------

    private async Task<VehicleDetailDto> NewVehicleAsync()
    {
        var branch = await Builders.CreateBranchAsync(Admin);
        return await Builders.CreateVehicleAsync(Admin, branch.Id);
    }

    private async Task<PagedResult<VehicleMovementDto>> GetMovementsAsync(ApiUser user, Guid vehicleId)
    {
        var response = await user.Http.GetAsync($"/api/vehicles/{vehicleId}/movements").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<PagedResult<VehicleMovementDto>>();
    }

    private async Task<PagedResult<VehicleListItemDto>> ListAsync(string query)
    {
        var response = await Admin.Http.GetAsync($"/api/vehicles?{query}").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<PagedResult<VehicleListItemDto>>();
    }
}
