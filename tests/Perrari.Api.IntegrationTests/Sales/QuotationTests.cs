using System.Net;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.Common;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Api.IntegrationTests.Sales;

[Collection(IntegrationCollection.Name)]
public class QuotationTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<(ApiUser Seller, SalesScenario Scenario)> PrepareAsync(decimal price = 100_000m)
    {
        var seller = await NewSellerAsync();
        return (seller, await SalesScenario.CreateAsync(Admin, seller, price));
    }

    private static async Task<QuotationSimulationDto> SimulateAsync(ApiUser user, Guid vehicleId, decimal? down, int term)
    {
        var response = await user.Http.PostJsonAsync("/api/quotations/simulate", new SimulateQuotationDto(vehicleId, down, term))
            .ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<QuotationSimulationDto>();
    }

    // ---------- Simulador ----------

    [Fact]
    public async Task Simulador_100000_a_12_meses_al_12_por_ciento_da_8884_88()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var sim = await SimulateAsync(seller, scenario.Vehicle.Id, null, 12);

        Assert.Equal(100_000m, sim.TotalAmount);
        Assert.Equal(0m, sim.DownPayment);
        Assert.Equal(100_000m, sim.AmountToFinance);
        Assert.Equal(12, sim.AnnualInterestRate);
        Assert.Equal(8_884.88m, sim.MonthlyPayment);
    }

    [Fact]
    public async Task Simulador_220000_a_24_meses_da_10356_16()
    {
        var (seller, scenario) = await PrepareAsync(220_000m);

        var sim = await SimulateAsync(seller, scenario.Vehicle.Id, null, 24);

        Assert.Equal(10_356.16m, sim.MonthlyPayment);
    }

    [Fact]
    public async Task Simulador_de_contado_no_tiene_mensualidad_y_el_enganche_es_el_total()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var sim = await SimulateAsync(seller, scenario.Vehicle.Id, null, 0);

        Assert.Null(sim.MonthlyPayment);
        Assert.Equal(100_000m, sim.DownPayment);
        Assert.Equal(0m, sim.AmountToFinance);
    }

    [Fact]
    public async Task Simulador_con_enganche_financia_solo_la_diferencia()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var sim = await SimulateAsync(seller, scenario.Vehicle.Id, 20_000m, 12);

        Assert.Equal(20_000m, sim.DownPayment);
        Assert.Equal(80_000m, sim.AmountToFinance);
        Assert.True(sim.MonthlyPayment is > 7_000m and < 7_200m);
    }

    [Fact]
    public async Task Simulador_con_enganche_igual_o_mayor_al_precio_responde_400()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var response = await seller.Http
            .PostJsonAsync("/api/quotations/simulate", new SimulateQuotationDto(scenario.Vehicle.Id, 100_000m, 12))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("DownPayment"));
    }

    [Fact]
    public async Task Simulador_no_guarda_nada_y_con_un_vehiculo_inexistente_responde_404()
    {
        var (seller, scenario) = await PrepareAsync();

        await SimulateAsync(seller, scenario.Vehicle.Id, null, 12);
        var list = await (await seller.Http.GetAsync("/api/quotations").ExpectAsync(HttpStatusCode.OK)).ReadAsync<PagedResult<QuotationListItemDto>>();
        Assert.Equal(0, list.TotalCount);

        await seller.Http.PostJsonAsync("/api/quotations/simulate", new SimulateQuotationDto(Guid.NewGuid(), null, 12))
            .ExpectAsync(HttpStatusCode.NotFound);
    }

    // ---------- Alta y folio ----------

    [Fact]
    public async Task Los_folios_de_cotizacion_son_consecutivos_COT_ANIO_0001()
    {
        var (seller, scenario) = await PrepareAsync();
        var second = await scenario.AnotherVehicleAsync(Admin);
        var year = Clock.UtcNow.Year;

        var q1 = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        var q2 = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, second.Id);

        Assert.Equal($"COT-{year}-0001", q1.QuotationNumber);
        Assert.Equal($"COT-{year}-0002", q2.QuotationNumber);
    }

    [Fact]
    public async Task La_cotizacion_toma_el_precio_del_vehiculo_la_vigencia_por_defecto_y_calcula_la_mensualidad()
    {
        var (seller, scenario) = await PrepareAsync(100_000m);

        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, downPayment: null, termMonths: 12);

        Assert.Equal(QuotationStatuses.Active, quotation.Status);
        Assert.Equal(100_000m, quotation.TotalAmount);
        Assert.Equal(8_884.88m, quotation.MonthlyPayment);
        Assert.Equal(DateOnly.FromDateTime(Clock.UtcNow).AddDays(15), quotation.ValidUntil);
        Assert.Equal(seller.Id, quotation.UserId);
        Assert.Equal(scenario.Client.Rfc, quotation.ClientRfc);
    }

    [Fact]
    public async Task Cotizar_con_vigencia_en_el_pasado_responde_400()
    {
        var (seller, scenario) = await PrepareAsync();
        var yesterday = DateOnly.FromDateTime(Clock.UtcNow).AddDays(-1);

        var response = await seller.Http
            .PostJsonAsync("/api/quotations/create", new CreateQuotationDto(scenario.Client.Id, scenario.Vehicle.Id, null, 12, yesterday))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.True((await response.ReadProblemAsync()).HasErrorFor("ValidUntil"));
    }

    [Fact]
    public async Task Cotizar_a_un_cliente_desactivado_responde_422_y_a_uno_inexistente_404()
    {
        var (seller, scenario) = await PrepareAsync();
        await Admin.Http.PostEmptyAsync($"/api/clients/{scenario.Client.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        await seller.Http
            .PostJsonAsync("/api/quotations/create", new CreateQuotationDto(scenario.Client.Id, scenario.Vehicle.Id, null, 12, null))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity);

        await seller.Http
            .PostJsonAsync("/api/quotations/create", new CreateQuotationDto(Guid.NewGuid(), scenario.Vehicle.Id, null, 12, null))
            .ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cotizar_un_vehiculo_que_no_esta_disponible_responde_409()
    {
        var (seller, scenario) = await PrepareAsync();
        await Admin.Http
            .PutJsonAsync($"/api/vehicles/{scenario.Vehicle.Id}/status", new Perrari.Application.DTOs.Inventarios.ChangeVehicleStatusDto("IN_MAINTENANCE"))
            .ExpectAsync(HttpStatusCode.OK);

        await seller.Http
            .PostJsonAsync("/api/quotations/create", new CreateQuotationDto(scenario.Client.Id, scenario.Vehicle.Id, null, 12, null))
            .ExpectAsync(HttpStatusCode.Conflict);
    }

    // ---------- Vigencia y cancelacion ----------

    [Fact]
    public async Task Una_cotizacion_activa_con_vigencia_pasada_se_ve_como_EXPIRED()
    {
        var (seller, scenario) = await PrepareAsync();
        var today = DateOnly.FromDateTime(Clock.UtcNow);
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, validUntil: today);

        Clock.Advance(TimeSpan.FromDays(2));

        var detail = await (await seller.Http.GetAsync($"/api/quotations/{quotation.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<QuotationDetailDto>();
        Assert.Equal(QuotationStatuses.Expired, detail.Status);

        var expired = await (await seller.Http.GetAsync("/api/quotations?status=EXPIRED").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<QuotationListItemDto>>();
        Assert.Equal(quotation.Id, Assert.Single(expired.Items).Id);

        var active = await (await seller.Http.GetAsync("/api/quotations?status=ACTIVE").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<PagedResult<QuotationListItemDto>>();
        Assert.Empty(active.Items);
    }

    [Fact]
    public async Task Cancelar_una_cotizacion_la_deja_CANCELLED_y_no_se_puede_cancelar_dos_veces()
    {
        var (seller, scenario) = await PrepareAsync();
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);

        var cancelled = await (await seller.Http.PostEmptyAsync($"/api/quotations/{quotation.Id}/cancel").ExpectAsync(HttpStatusCode.OK))
            .ReadAsync<QuotationDetailDto>();
        Assert.Equal(QuotationStatuses.Cancelled, cancelled.Status);

        await seller.Http.PostEmptyAsync($"/api/quotations/{quotation.Id}/cancel").ExpectAsync(HttpStatusCode.Conflict);
        await seller.Http.PostEmptyAsync($"/api/quotations/{Guid.NewGuid()}/cancel").ExpectAsync(HttpStatusCode.NotFound);
    }

    // ---------- Listado ----------

    [Fact]
    public async Task Listado_filtra_por_cliente_vehiculo_y_busca_por_folio()
    {
        var (seller, scenario) = await PrepareAsync();
        var otherVehicle = await scenario.AnotherVehicleAsync(Admin);
        var otherClient = await Builders.CreateClientAsync(Admin);

        var q1 = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id);
        var q2 = await Builders.CreateQuotationAsync(seller, otherClient.Id, otherVehicle.Id);

        async Task<PagedResult<QuotationListItemDto>> List(string query)
            => await (await seller.Http.GetAsync($"/api/quotations?{query}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<PagedResult<QuotationListItemDto>>();

        Assert.Equal(q1.Id, Assert.Single((await List($"clientId={scenario.Client.Id}")).Items).Id);
        Assert.Equal(q2.Id, Assert.Single((await List($"vehicleId={otherVehicle.Id}")).Items).Id);
        Assert.Equal(q2.Id, Assert.Single((await List($"search={q2.QuotationNumber}")).Items).Id);
        Assert.Equal(2, (await List("")).TotalCount);
    }

    [Fact]
    public async Task Cotizacion_inexistente_responde_404()
    {
        var (seller, _) = await PrepareAsync();

        await seller.Http.GetAsync($"/api/quotations/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);
    }
}
