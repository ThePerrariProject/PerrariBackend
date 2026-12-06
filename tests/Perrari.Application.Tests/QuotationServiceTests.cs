using FluentValidation;
using Perrari.Application.Common.Exceptions;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;
using Perrari.Domain.Exceptions;
using Xunit;

namespace Perrari.Application.Tests;

public class QuotationServiceTests
{
    private readonly SalesHarness _h = new();

    private Task<QuotationDetailDto> CreateAsync(Guid clientId, Guid vehicleId, decimal? down = 100_000m, int term = 24, DateOnly? validUntil = null)
        => _h.QuotationService.CreateAsync(new CreateQuotationDto(clientId, vehicleId, down, term, validUntil));

    // ---------- Simulador ----------

    [Fact]
    public async Task Simulate_uses_the_vehicle_price_and_the_configured_rate()
    {
        var vehicle = _h.AddVehicle();

        var sim = await _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, 100_000m, 24));

        Assert.Equal(320_000m, sim.TotalAmount);
        Assert.Equal(220_000m, sim.AmountToFinance);
        Assert.Equal(FinancingCalculator.MonthlyPayment(320_000m, 100_000m, 24, 12m), sim.MonthlyPayment);
        Assert.Equal(12m, sim.AnnualInterestRate);
        Assert.Equal(0, _h.Uow.Saves); // simular no guarda nada
    }

    [Fact]
    public async Task Simulate_cash_has_nothing_to_finance_and_no_monthly_payment()
    {
        var vehicle = _h.AddVehicle();

        var sim = await _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, null, 0));

        Assert.Equal(320_000m, sim.DownPayment);
        Assert.Equal(0m, sim.AmountToFinance);
        Assert.Null(sim.MonthlyPayment);
    }

    [Fact]
    public async Task Simulate_without_down_payment_finances_the_full_price()
    {
        var vehicle = _h.AddVehicle();

        var sim = await _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, null, 12));

        Assert.Equal(0m, sim.DownPayment);
        Assert.Equal(320_000m, sim.AmountToFinance);
    }

    [Fact]
    public async Task Simulate_rejects_bad_input_and_unknown_vehicle()
    {
        var vehicle = _h.AddVehicle();

        await Assert.ThrowsAsync<ValidationException>(() =>
            _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, 320_000m, 12)));      // enganche = total con plazo
        await Assert.ThrowsAsync<ValidationException>(() =>
            _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, -1m, 12)));
        await Assert.ThrowsAsync<ValidationException>(() =>
            _h.QuotationService.SimulateAsync(new SimulateQuotationDto(vehicle.Id, 0m, 121)));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _h.QuotationService.SimulateAsync(new SimulateQuotationDto(Guid.NewGuid(), 0m, 12)));
    }

    // ---------- Alta ----------

    [Fact]
    public async Task Create_assigns_the_folio_default_validity_advisor_and_saves_once()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();

        var created = await CreateAsync(client.Id, vehicle.Id);

        Assert.Equal("COT-2026-0001", created.QuotationNumber);
        Assert.Equal(QuotationStatuses.Active, created.Status);
        Assert.Equal(SalesHarness.Today.AddDays(15), created.ValidUntil);
        Assert.Equal("ana", created.AdvisorName);
        Assert.Equal(220_000m, created.AmountToFinance);
        Assert.Equal(1, _h.Uow.Saves);
    }

    [Fact]
    public async Task Folios_are_consecutive_and_restart_every_year()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();

        Assert.Equal("COT-2026-0001", (await CreateAsync(client.Id, vehicle.Id)).QuotationNumber);
        Assert.Equal("COT-2026-0002", (await CreateAsync(client.Id, vehicle.Id)).QuotationNumber);

        _h.Time.UtcNow = new DateTime(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc);
        Assert.Equal("COT-2027-0001", (await CreateAsync(client.Id, vehicle.Id)).QuotationNumber);
    }

    [Fact]
    public async Task Cash_quotation_has_down_payment_equal_to_the_total()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();

        var created = await CreateAsync(client.Id, vehicle.Id, down: null, term: 0);

        Assert.Equal(320_000m, created.DownPayment);
        Assert.Null(created.MonthlyPayment);
    }

    [Fact]
    public async Task Create_rejects_unknown_or_inactive_client_and_unavailable_vehicle()
    {
        var vehicle = _h.AddVehicle();
        var inactive = _h.AddClient("Inactivo", "AAAA010101AAA", active: false);
        var sold = _h.AddVehicle("ZFF296GTB0000002A");
        sold.MarkAsSold(SalesHarness.Start);
        var client = _h.AddClient();

        await Assert.ThrowsAsync<NotFoundException>(() => CreateAsync(Guid.NewGuid(), vehicle.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => CreateAsync(client.Id, Guid.NewGuid()));
        await Assert.ThrowsAsync<DomainException>(() => CreateAsync(inactive.Id, vehicle.Id));
        await Assert.ThrowsAsync<ConflictException>(() => CreateAsync(client.Id, sold.Id));
        Assert.Empty(_h.Quotations.Store);
    }

    [Fact]
    public async Task Create_rejects_past_validity_and_bad_down_payment()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();

        await Assert.ThrowsAsync<ValidationException>(() =>
            CreateAsync(client.Id, vehicle.Id, validUntil: SalesHarness.Today.AddDays(-1)));
        await Assert.ThrowsAsync<ValidationException>(() => CreateAsync(client.Id, vehicle.Id, down: 320_000m));
        await Assert.ThrowsAsync<ValidationException>(() => CreateAsync(client.Id, vehicle.Id, down: 1.234m));
    }

    [Fact]
    public async Task Create_without_a_user_is_unauthorized()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();
        _h.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => CreateAsync(client.Id, vehicle.Id));
    }

    // ---------- Vigencia ----------

    [Fact]
    public async Task An_active_quotation_past_its_validity_is_shown_as_expired()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();
        var created = await CreateAsync(client.Id, vehicle.Id, validUntil: SalesHarness.Today);

        Assert.Equal(QuotationStatuses.Active, (await _h.QuotationService.GetAsync(created.Id)).Status);

        _h.Time.UtcNow = SalesHarness.Start.AddDays(2);

        Assert.Equal(QuotationStatuses.Expired, (await _h.QuotationService.GetAsync(created.Id)).Status);
        Assert.Equal(1, (await _h.QuotationService.ListAsync(new QuotationListQueryDto { Status = QuotationStatuses.Expired })).TotalCount);
        Assert.Equal(0, (await _h.QuotationService.ListAsync(new QuotationListQueryDto { Status = QuotationStatuses.Active })).TotalCount);
    }

    // ---------- Cancelación ----------

    [Fact]
    public async Task Cancel_marks_it_cancelled_and_cannot_be_repeated()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();
        var created = await CreateAsync(client.Id, vehicle.Id);

        var cancelled = await _h.QuotationService.CancelAsync(created.Id);

        Assert.Equal(QuotationStatuses.Cancelled, cancelled.Status);
        await Assert.ThrowsAsync<ConflictException>(() => _h.QuotationService.CancelAsync(created.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => _h.QuotationService.CancelAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Cancel_rejects_an_expired_quotation()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();
        var created = await CreateAsync(client.Id, vehicle.Id, validUntil: SalesHarness.Today);
        _h.Time.UtcNow = SalesHarness.Start.AddDays(3);

        await Assert.ThrowsAsync<ConflictException>(() => _h.QuotationService.CancelAsync(created.Id));
    }

    // ---------- Consultas ----------

    [Fact]
    public async Task Get_unknown_is_404()
        => await Assert.ThrowsAsync<NotFoundException>(() => _h.QuotationService.GetAsync(Guid.NewGuid()));

    [Fact]
    public async Task List_filters_by_client_and_advisor_and_paginates()
    {
        var one = _h.AddClient("Uno", "AAAA010101AAA");
        var two = _h.AddClient("Dos", "BBBB010101BBB");
        var vehicle = _h.AddVehicle();
        await CreateAsync(one.Id, vehicle.Id);
        await CreateAsync(one.Id, vehicle.Id);
        _h.CurrentUser.UserId = _h.Luis.Id;
        await CreateAsync(two.Id, vehicle.Id);

        Assert.Equal(2, (await _h.QuotationService.ListAsync(new QuotationListQueryDto { ClientId = one.Id })).TotalCount);
        Assert.Equal(1, (await _h.QuotationService.ListAsync(new QuotationListQueryDto { UserId = _h.Luis.Id })).TotalCount);

        var page = await _h.QuotationService.ListAsync(new QuotationListQueryDto { Page = 2, PageSize = 2 });
        Assert.Single(page.Items);
        Assert.Equal(3, page.TotalCount);
    }

    [Fact]
    public async Task List_rejects_bad_paging_and_unknown_status()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _h.QuotationService.ListAsync(new QuotationListQueryDto { Page = 0 }));
        await Assert.ThrowsAsync<ValidationException>(() => _h.QuotationService.ListAsync(new QuotationListQueryDto { PageSize = 101 }));
        await Assert.ThrowsAsync<ValidationException>(() => _h.QuotationService.ListAsync(new QuotationListQueryDto { Status = "RARO" }));
    }
}
