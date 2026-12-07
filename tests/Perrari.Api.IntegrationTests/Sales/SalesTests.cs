using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Inventarios;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Api.IntegrationTests.Sales;

[Collection(IntegrationCollection.Name)]
public class SalesTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<(ApiUser Seller, SalesScenario Scenario)> PrepareAsync(decimal price = 100_000m, bool lockVehicle = true)
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller, price);

        if (lockVehicle)
            await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        return (seller, scenario);
    }

    private static async Task<HttpResponseMessage> ExpectAnyAsync(Task<HttpResponseMessage> pending, params HttpStatusCode[] allowed)
    {
        var response = await pending;
        if (!allowed.Contains(response.StatusCode))
        {
            Assert.Fail($"Se esperaba uno de [{string.Join(", ", allowed)}] y llego {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        return response;
    }

    // ---------- Cierre por metodo de pago ----------

    [Theory]
    [InlineData(PaymentMethods.Cash)]
    [InlineData(PaymentMethods.Transfer)]
    [InlineData(PaymentMethods.Card)]
    public async Task Pago_de_contado_deja_el_enganche_igual_al_total_y_la_venta_COMPLETED(string method)
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        // Aunque se mande otro enganche, con estos metodos se paga todo
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, method, downPayment: 5_000m);

        Assert.Equal(SaleStatuses.Completed, sale.Status);
        Assert.Equal(100_000m, sale.TotalAmount);
        Assert.Equal(100_000m, sale.DownPayment);
        Assert.Equal(0m, sale.BalanceDue);
        Assert.Equal(method, sale.PaymentMethod);
        Assert.Equal(seller.Id, sale.AdvisorId);
    }

    [Fact]
    public async Task Financiamiento_con_enganche_deja_la_venta_PENDING_PAYMENT_con_el_saldo_correcto()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Financing, downPayment: 20_000m);

        Assert.Equal(SaleStatuses.PendingPayment, sale.Status);
        Assert.Equal(20_000m, sale.DownPayment);
        Assert.Equal(80_000m, sale.BalanceDue);
    }

    [Fact]
    public async Task Financiamiento_sin_enganche_usa_cero_y_el_saldo_es_el_total()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Financing);

        Assert.Equal(0m, sale.DownPayment);
        Assert.Equal(100_000m, sale.BalanceDue);
        Assert.Equal(SaleStatuses.PendingPayment, sale.Status);
    }

    [Fact]
    public async Task Financiamiento_con_enganche_igual_o_mayor_al_total_se_rechaza()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        await ExpectAnyAsync(
            Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Financing, 100_000m),
            HttpStatusCode.BadRequest, HttpStatusCode.UnprocessableEntity);

        // Nada cambio: el vehiculo sigue apartado y disponible
        var vehicle = await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
        Assert.True(vehicle.IsLocked);
    }

    [Fact]
    public async Task Metodo_de_pago_desconocido_se_rechaza()
    {
        var (seller, scenario) = await PrepareAsync();

        await ExpectAnyAsync(
            Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, "BITCOIN"),
            HttpStatusCode.BadRequest, HttpStatusCode.UnprocessableEntity);
    }

    // ---------- Folios ----------

    [Fact]
    public async Task Los_folios_de_venta_son_consecutivos_VTA_ANIO_0001()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var second = await scenario.AnotherVehicleAsync(Admin);
        var year = Clock.UtcNow.Year;

        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);
        var s1 = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        await Builders.LockVehicleAsync(seller, second.Id);
        var s2 = await Builders.CloseSaleAsync(seller, scenario.Client.Id, second.Id);

        Assert.Equal($"VTA-{year}-0001", s1.SaleNumber);
        Assert.Equal($"VTA-{year}-0002", s2.SaleNumber);
    }

    // ---------- Transaccion atomica ----------

    [Fact]
    public async Task Cerrar_la_venta_crea_la_venta_marca_el_vehiculo_SOLD_libera_el_apartado_y_acepta_la_cotizacion()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, downPayment: 20_000m, termMonths: 12);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id);

        // Hereda total y enganche de la cotizacion
        Assert.Equal(quotation.Id, sale.QuotationId);
        Assert.Equal(quotation.QuotationNumber, sale.QuotationNumber);
        Assert.Equal(100_000m, sale.TotalAmount);
        Assert.Equal(20_000m, sale.DownPayment);

        // La venta existe
        var stored = await (await seller.Http.GetAsync($"/api/sales/{sale.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<SaleDetailDto>();
        Assert.Equal(sale.SaleNumber, stored.SaleNumber);

        // El vehiculo quedo vendido y sin apartado
        var vehicle = await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id);
        Assert.Equal(VehicleStatuses.Sold, vehicle.Status);
        Assert.False(vehicle.IsLocked);
        Assert.Null(vehicle.LockedByUserId);

        // La cotizacion quedo aceptada
        var accepted = await (await seller.Http.GetAsync($"/api/quotations/{quotation.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<QuotationDetailDto>();
        Assert.Equal(QuotationStatuses.Accepted, accepted.Status);
    }

    [Fact]
    public async Task El_total_de_la_venta_es_el_de_la_cotizacion_aunque_el_precio_del_vehiculo_cambie_despues()
    {
        var (seller, scenario) = await PrepareAsync(lockVehicle: false);
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, termMonths: 0);

        await Admin.Http
            .PutJsonAsync($"/api/vehicles/{scenario.Vehicle.Id}", new UpdateVehicleDto("Ferrari", "Roma", 2024, "Rojo", 150_000m, null))
            .ExpectAsync(HttpStatusCode.OK);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id);

        Assert.Equal(100_000m, sale.TotalAmount);
    }

    [Fact]
    public async Task Una_venta_sin_cotizacion_toma_el_precio_del_vehiculo()
    {
        var (seller, scenario) = await PrepareAsync(250_000m);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        Assert.Equal(250_000m, sale.TotalAmount);
        Assert.Null(sale.QuotationId);
    }

    // ---------- 409 y 422 ----------

    [Fact]
    public async Task Cerrar_sin_apartar_el_vehiculo_responde_409_y_no_cambia_nada()
    {
        var (seller, scenario) = await PrepareAsync(lockVehicle: false);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.Conflict);

        Assert.Equal(VehicleStatuses.Available, (await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id)).Status);
        var list = await (await seller.Http.GetAsync("/api/sales").ExpectAsync(HttpStatusCode.OK)).ReadAsync<PagedResult<SaleListItemDto>>();
        Assert.Equal(0, list.TotalCount);
    }

    [Fact]
    public async Task Cerrar_con_el_vehiculo_apartado_por_otro_asesor_responde_409()
    {
        var (_, scenario) = await PrepareAsync();   // el vehiculo lo aparto el primer vendedor
        var other = await NewSellerAsync();

        await Builders.TryCloseSaleAsync(other, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cerrar_con_el_apartado_vencido_responde_409()
    {
        var (seller, scenario) = await PrepareAsync();

        Clock.Advance(TimeSpan.FromMinutes(31));

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cerrar_con_una_cotizacion_vencida_responde_409()
    {
        var (seller, scenario) = await PrepareAsync(lockVehicle: false);
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id,
            validUntil: DateOnly.FromDateTime(Clock.UtcNow));

        Clock.Advance(TimeSpan.FromDays(2));
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id)
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cerrar_con_una_cotizacion_cancelada_responde_409()
    {
        var (seller, scenario) = await PrepareAsync();
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        await seller.Http.PostEmptyAsync($"/api/quotations/{quotation.Id}/cancel").ExpectAsync(HttpStatusCode.OK);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id)
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Una_cotizacion_ya_usada_no_sirve_para_otra_venta()
    {
        var (seller, scenario) = await PrepareAsync();
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id);

        // Se cancela la venta y se intenta revender con la misma cotizacion (sigue ACCEPTED)
        await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("Cliente se arrepintio")).ExpectAsync(HttpStatusCode.OK);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id)
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cotizacion_de_otro_cliente_o_de_otro_vehiculo_responde_409()
    {
        var (seller, scenario) = await PrepareAsync();
        var otherClient = await Builders.CreateClientAsync(Admin);
        var otherVehicle = await scenario.AnotherVehicleAsync(Admin);

        var forOtherClient = await Builders.CreateQuotationAsync(seller, otherClient.Id, scenario.Vehicle.Id);
        var forOtherVehicle = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, otherVehicle.Id);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: forOtherClient.Id)
            .ExpectAsync(HttpStatusCode.Conflict);
        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: forOtherVehicle.Id)
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cotizacion_cliente_o_vehiculo_inexistentes_responden_404()
    {
        var (seller, scenario) = await PrepareAsync();

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: Guid.NewGuid())
            .ExpectAsync(HttpStatusCode.NotFound);
        await Builders.TryCloseSaleAsync(seller, Guid.NewGuid(), scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.NotFound);
        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, Guid.NewGuid()).ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cerrar_la_venta_de_un_cliente_desactivado_responde_422()
    {
        var (seller, scenario) = await PrepareAsync();
        await Admin.Http.PostEmptyAsync($"/api/clients/{scenario.Client.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(VehicleStatuses.Available, (await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id)).Status);
    }

    [Fact]
    public async Task Un_vehiculo_ya_vendido_no_se_puede_vender_otra_vez()
    {
        var (seller, scenario) = await PrepareAsync();
        await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.Conflict);
    }

    // ---------- Concurrencia ----------

    [Fact]
    public async Task Dos_cierres_simultaneos_del_mismo_vehiculo_dejan_una_sola_venta()
    {
        // Se repite para detectar carreras: siempre debe haber un 201 y un 409, y una sola venta activa.
        for (var round = 0; round < 5; round++)
        {
            var (seller, scenario) = await PrepareAsync();
            var secondClient = await Builders.CreateClientAsync(Admin);

            var responses = await Task.WhenAll(
                Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id),
                Builders.TryCloseSaleAsync(seller, secondClient.Id, scenario.Vehicle.Id));

            var codes = responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();
            Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }, codes);

            var active = await seller.Http.GetAsync($"/api/sales?vehicleId={scenario.Vehicle.Id}").ExpectAsync(HttpStatusCode.OK);
            var page = await active.ReadAsync<PagedResult<SaleListItemDto>>();
            Assert.Equal(1, page.TotalCount);
            Assert.Equal(VehicleStatuses.Sold, (await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id)).Status);
        }
    }

    [Fact]
    public async Task Dos_asesores_cerrando_a_la_vez_el_mismo_vehiculo_solo_vende_quien_lo_aparto()
    {
        var (owner, scenario) = await PrepareAsync();
        var intruder = await NewSellerAsync();

        var responses = await Task.WhenAll(
            Builders.TryCloseSaleAsync(owner, scenario.Client.Id, scenario.Vehicle.Id),
            Builders.TryCloseSaleAsync(intruder, scenario.Client.Id, scenario.Vehicle.Id));

        Assert.Equal(HttpStatusCode.Created, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, responses[1].StatusCode);
    }

    // ---------- Cancelacion ----------

    [Fact]
    public async Task El_asesor_dueno_cancela_la_venta_el_vehiculo_vuelve_a_AVAILABLE_y_la_cotizacion_sigue_ACCEPTED()
    {
        var (seller, scenario) = await PrepareAsync();
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, quotationId: quotation.Id);

        var cancelled = await (await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("El cliente no obtuvo credito"))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<SaleDetailDto>();

        Assert.Equal(SaleStatuses.Cancelled, cancelled.Status);
        Assert.Equal("El cliente no obtuvo credito", cancelled.CancellationReason);

        var vehicle = await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
        Assert.False(vehicle.IsLocked);

        var q = await (await seller.Http.GetAsync($"/api/quotations/{quotation.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<QuotationDetailDto>();
        Assert.Equal(QuotationStatuses.Accepted, q.Status);
    }

    [Fact]
    public async Task Un_administrador_puede_cancelar_la_venta_de_otro_asesor()
    {
        var (seller, scenario) = await PrepareAsync();
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        await Admin.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("Cancelada por gerencia"))
            .ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Otro_asesor_no_puede_cancelar_la_venta_y_responde_403()
    {
        var (seller, scenario) = await PrepareAsync();
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        var other = await NewSellerAsync();

        await other.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("No es mia"))
            .ExpectAsync(HttpStatusCode.Forbidden);

        Assert.Equal(VehicleStatuses.Sold, (await Builders.GetVehicleAsync(Admin, scenario.Vehicle.Id)).Status);
    }

    [Fact]
    public async Task Cancelar_una_venta_ya_cancelada_responde_422()
    {
        var (seller, scenario) = await PrepareAsync();
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("Primera")).ExpectAsync(HttpStatusCode.OK);

        await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto("Segunda"))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Cancelar_sin_motivo_responde_400(string reason)
    {
        var (seller, scenario) = await PrepareAsync();
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        var response = await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto(reason))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("Reason"));
    }

    [Fact]
    public async Task El_motivo_de_cancelacion_admite_500_caracteres_y_rechaza_501()
    {
        var (seller, scenario) = await PrepareAsync();
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto(new string('x', 501)))
            .ExpectAsync(HttpStatusCode.BadRequest);

        var ok = await (await seller.Http.PostJsonAsync($"/api/sales/{sale.Id}/cancel", new CancelSaleDto(new string('x', 500)))
            .ExpectAsync(HttpStatusCode.OK)).ReadAsync<SaleDetailDto>();
        Assert.Equal(500, ok.CancellationReason!.Length);
    }

    [Fact]
    public async Task Cancelar_una_venta_inexistente_responde_404()
    {
        var (seller, _) = await PrepareAsync();

        await seller.Http.PostJsonAsync($"/api/sales/{Guid.NewGuid()}/cancel", new CancelSaleDto("x")).ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Revender_un_vehiculo_cancelado_genera_un_folio_nuevo_y_deja_las_dos_ventas_en_el_historial()
    {
        var (seller, scenario) = await PrepareAsync();
        var first = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        await seller.Http.PostJsonAsync($"/api/sales/{first.Id}/cancel", new CancelSaleDto("Se cayo la operacion")).ExpectAsync(HttpStatusCode.OK);

        var otherClient = await Builders.CreateClientAsync(Admin);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);
        var second = await Builders.CloseSaleAsync(seller, otherClient.Id, scenario.Vehicle.Id);

        Assert.NotEqual(first.SaleNumber, second.SaleNumber);
        Assert.Equal($"VTA-{Clock.UtcNow.Year}-0002", second.SaleNumber);

        var all = await (await seller.Http.GetAsync($"/api/sales?vehicleId={scenario.Vehicle.Id}").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<SaleListItemDto>>();
        Assert.Equal(2, all.TotalCount);
        Assert.Single(all.Items, s => s.Status == SaleStatuses.Cancelled);
    }

    // ---------- Consultas ----------

    [Fact]
    public async Task El_comprobante_trae_cliente_vehiculo_y_saldo()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);
        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Financing, 30_000m);

        var receipt = await (await seller.Http.GetAsync($"/api/sales/{sale.Id}/receipt").ExpectAsync(HttpStatusCode.OK)).ReadAsync<SaleReceiptDto>();

        Assert.Equal(sale.SaleNumber, receipt.SaleNumber);
        Assert.Equal(scenario.Client.Rfc, receipt.Client.Rfc);
        Assert.Equal(scenario.Vehicle.Vin, receipt.Vehicle.Vin);
        Assert.Equal(70_000m, receipt.BalanceDue);
        Assert.Equal(PaymentMethods.Financing, receipt.PaymentMethod);
    }

    [Fact]
    public async Task El_listado_de_ventas_filtra_por_estado_metodo_cliente_asesor_y_fechas()
    {
        var seller = await NewSellerAsync();
        var other = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var secondClient = await Builders.CreateClientAsync(Admin);
        var v2 = await scenario.AnotherVehicleAsync(Admin);
        var v3 = await scenario.AnotherVehicleAsync(Admin);

        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);
        var cash = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Cash);
        await Builders.LockVehicleAsync(seller, v2.Id);
        var financed = await Builders.CloseSaleAsync(seller, secondClient.Id, v2.Id, PaymentMethods.Financing, 10_000m);
        await Builders.LockVehicleAsync(other, v3.Id);
        var byOther = await Builders.CloseSaleAsync(other, scenario.Client.Id, v3.Id, PaymentMethods.Transfer);

        async Task<PagedResult<SaleListItemDto>> List(string query)
            => await (await Admin.Http.GetAsync($"/api/sales?{query}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<PagedResult<SaleListItemDto>>();

        Assert.Equal(3, (await List("")).TotalCount);
        Assert.Equal(financed.Id, Assert.Single((await List($"status={SaleStatuses.PendingPayment}")).Items).Id);
        Assert.Equal(cash.Id, Assert.Single((await List($"paymentMethod={PaymentMethods.Cash}")).Items).Id);
        Assert.Equal(2, (await List($"clientId={scenario.Client.Id}")).TotalCount);
        Assert.Equal(byOther.Id, Assert.Single((await List($"userId={other.Id}")).Items).Id);
        Assert.Equal(cash.Id, Assert.Single((await List($"search={cash.SaleNumber}")).Items).Id);

        var today = DateOnly.FromDateTime(Clock.UtcNow);
        Assert.Equal(3, (await List($"from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}")).TotalCount);
        Assert.Equal(0, (await List($"from={today.AddDays(1):yyyy-MM-dd}")).TotalCount);

        var page = await List("page=2&pageSize=2");
        Assert.Equal(3, page.TotalCount);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task El_historial_de_ventas_de_un_cliente_solo_trae_las_suyas_y_404_si_no_existe()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var otherClient = await Builders.CreateClientAsync(Admin);
        var v2 = await scenario.AnotherVehicleAsync(Admin);

        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);
        var mine = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        await Builders.LockVehicleAsync(seller, v2.Id);
        await Builders.CloseSaleAsync(seller, otherClient.Id, v2.Id);

        var history = await (await seller.Http.GetAsync($"/api/clients/{scenario.Client.Id}/sales").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<SaleListItemDto>>();
        Assert.Equal(mine.Id, Assert.Single(history.Items).Id);

        await seller.Http.GetAsync($"/api/clients/{Guid.NewGuid()}/sales").ExpectAsync(HttpStatusCode.NotFound);

        // Un cliente sin compras tiene historial vacio, no 404
        var empty = await Builders.CreateClientAsync(Admin);
        var none = await (await seller.Http.GetAsync($"/api/clients/{empty.Id}/sales").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<SaleListItemDto>>();
        Assert.Equal(0, none.TotalCount);
    }

    [Fact]
    public async Task Venta_inexistente_responde_404()
    {
        var (seller, _) = await PrepareAsync();

        await seller.Http.GetAsync($"/api/sales/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);
        await seller.Http.GetAsync($"/api/sales/{Guid.NewGuid()}/receipt").ExpectAsync(HttpStatusCode.NotFound);
    }
}
