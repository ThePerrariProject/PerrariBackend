using FluentValidation;
using Perrari.Application.Common.Exceptions;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;
using Perrari.Domain.Exceptions;
using Xunit;

namespace Perrari.Application.Tests;

public class SaleServiceTests
{
    private readonly SalesHarness _h = new();

    private Task<SaleDetailDto> CloseAsync(Guid clientId, Guid vehicleId, string method = PaymentMethods.Cash, decimal? down = null, Guid? quotationId = null)
        => _h.SaleService.CloseAsync(new CloseSaleDto(clientId, vehicleId, quotationId, method, down));

    // ---------- Cierre ----------

    [Fact]
    public async Task Close_cash_registers_the_sale_sells_the_vehicle_and_saves_once()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);

        var sale = await CloseAsync(client.Id, vehicle.Id);

        Assert.Equal("VTA-2026-0001", sale.SaleNumber);
        Assert.Equal(SaleStatuses.Completed, sale.Status);
        Assert.Equal(320_000m, sale.TotalAmount);
        Assert.Equal(320_000m, sale.DownPayment);
        Assert.Equal(0m, sale.BalanceDue);
        Assert.Equal("ana", sale.AdvisorName);
        Assert.Equal(VehicleStatuses.Sold, vehicle.Status);
        Assert.False(vehicle.IsLocked);
        Assert.Equal(1, _h.Uow.Saves);
    }

    [Fact]
    public async Task Close_with_financing_is_pending_payment_with_the_balance()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);

        var sale = await CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, 100_000m);

        Assert.Equal(SaleStatuses.PendingPayment, sale.Status);
        Assert.Equal(100_000m, sale.DownPayment);
        Assert.Equal(220_000m, sale.BalanceDue);
    }

    [Fact]
    public async Task Financing_without_down_payment_owes_the_full_price()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);

        var sale = await CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing);

        Assert.Equal(0m, sale.DownPayment);
        Assert.Equal(320_000m, sale.BalanceDue);
    }

    [Fact]
    public async Task Financing_with_down_payment_equal_to_the_total_is_rejected_and_nothing_changes()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);

        await Assert.ThrowsAsync<DomainException>(() => CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, 320_000m));

        Assert.Empty(_h.Sales.Store);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
        Assert.Equal(0, _h.Uow.Saves);
    }

    [Fact]
    public async Task Close_requires_a_valid_method()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);

        await Assert.ThrowsAsync<ValidationException>(() => CloseAsync(client.Id, vehicle.Id, "BITCOIN"));
        await Assert.ThrowsAsync<ValidationException>(() => CloseAsync(client.Id, vehicle.Id, ""));
    }

    // ---------- Reglas del apartado y del vehículo ----------

    [Fact]
    public async Task Close_without_a_lock_is_a_conflict()
    {
        var client = _h.AddClient();
        var vehicle = _h.AddVehicle();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(client.Id, vehicle.Id));

        Assert.Contains("apart", ex.Message);
        Assert.Empty(_h.Sales.Store);
    }

    [Fact]
    public async Task Close_a_vehicle_locked_by_another_advisor_is_a_conflict()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Luis.Id);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(client.Id, vehicle.Id));

        Assert.Contains("otro asesor", ex.Message);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
    }

    [Fact]
    public async Task Close_with_an_expired_lock_is_a_conflict()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        _h.Time.UtcNow = SalesHarness.Start.AddMinutes(31);

        await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(client.Id, vehicle.Id));
    }

    [Fact]
    public async Task A_vehicle_cannot_be_sold_twice()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        await CloseAsync(client.Id, vehicle.Id);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(client.Id, vehicle.Id));

        Assert.Contains("vendido", ex.Message);
        Assert.Single(_h.Sales.Store);
    }

    [Fact]
    public async Task Close_rejects_unknown_inactive_client_and_unknown_vehicle()
    {
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var inactive = _h.AddClient("Inactivo", "AAAA010101AAA", active: false);

        await Assert.ThrowsAsync<NotFoundException>(() => CloseAsync(Guid.NewGuid(), vehicle.Id));
        await Assert.ThrowsAsync<DomainException>(() => CloseAsync(inactive.Id, vehicle.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => CloseAsync(_h.AddClient("Otro", "BBBB010101BBB").Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Close_without_a_user_is_unauthorized()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        _h.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() => CloseAsync(client.Id, vehicle.Id));
    }

    [Fact]
    public async Task Folios_are_consecutive()
    {
        var client = _h.AddClient();
        var first = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000001A");
        var second = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000002A");

        Assert.Equal("VTA-2026-0001", (await CloseAsync(client.Id, first.Id)).SaleNumber);
        Assert.Equal("VTA-2026-0002", (await CloseAsync(client.Id, second.Id)).SaleNumber);
    }

    // ---------- Cotización ----------

    private async Task<QuotationDetailDto> QuoteAsync(Guid clientId, Guid vehicleId, DateOnly? validUntil = null)
        => await _h.QuotationService.CreateAsync(new CreateQuotationDto(clientId, vehicleId, 100_000m, 24, validUntil));

    [Fact]
    public async Task Close_with_a_quotation_uses_its_amounts_and_accepts_it()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var quotation = await QuoteAsync(client.Id, vehicle.Id);

        var sale = await CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id);

        Assert.Equal(quotation.TotalAmount, sale.TotalAmount);
        Assert.Equal(quotation.DownPayment, sale.DownPayment);
        Assert.Equal(quotation.Id, sale.QuotationId);
        Assert.Equal("COT-2026-0001", sale.QuotationNumber);
        Assert.Equal(QuotationStatuses.Accepted, _h.Quotations.Store.Single().Status);
        Assert.Equal(2, _h.Uow.Saves); // una al cotizar y una al cerrar (venta, vehículo y cotización juntos)
    }

    [Fact]
    public async Task Close_with_a_quotation_of_another_client_or_vehicle_is_a_conflict()
    {
        var client = _h.AddClient();
        var other = _h.AddClient("Otro", "BBBB010101BBB");
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var quotation = await QuoteAsync(other.Id, vehicle.Id);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id));
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
    }

    [Fact]
    public async Task Close_with_an_expired_quotation_is_a_conflict()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var quotation = await QuoteAsync(client.Id, vehicle.Id, SalesHarness.Today);

        _h.Time.UtcNow = SalesHarness.Start.AddDays(1);
        Assert.True(await _h.Vehicles.TryLockAsync(vehicle.Id, _h.Ana.Id, _h.Time.UtcNow, _h.Time.UtcNow.AddMinutes(-30)));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id));

        Assert.Contains("venció", ex.Message);
    }

    [Fact]
    public async Task Close_with_a_cancelled_or_unknown_quotation_fails()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var quotation = await QuoteAsync(client.Id, vehicle.Id);
        await _h.QuotationService.CancelAsync(quotation.Id);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: Guid.NewGuid()));
    }

    [Fact]
    public async Task A_quotation_cannot_be_used_in_two_sales()
    {
        var client = _h.AddClient();
        var vehicle = await _h.AddLockedVehicleAsync(_h.Ana.Id);
        var quotation = await QuoteAsync(client.Id, vehicle.Id);
        var sale = await CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id);

        await _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Se cayó el crédito"));
        Assert.True(await _h.Vehicles.TryLockAsync(vehicle.Id, _h.Ana.Id, _h.Time.UtcNow, _h.Time.UtcNow.AddMinutes(-30)));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            CloseAsync(client.Id, vehicle.Id, PaymentMethods.Financing, quotationId: quotation.Id));

        Assert.Contains("ya se usó", ex.Message);
    }

    // ---------- Cancelación ----------

    private async Task<SaleDetailDto> SoldAsync(Vehicle? vehicle = null)
    {
        var client = _h.Clients.Store.FirstOrDefault() ?? _h.AddClient();
        vehicle ??= await _h.AddLockedVehicleAsync(_h.Ana.Id);
        return await CloseAsync(client.Id, vehicle.Id);
    }

    [Fact]
    public async Task The_advisor_who_closed_it_can_cancel_and_the_vehicle_returns_to_stock()
    {
        var sale = await SoldAsync();
        var vehicle = _h.Vehicles.Store.Single();

        var cancelled = await _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("  El cliente se arrepintió  "));

        Assert.Equal(SaleStatuses.Cancelled, cancelled.Status);
        Assert.Equal("El cliente se arrepintió", cancelled.CancellationReason);
        Assert.Equal(VehicleStatuses.Available, vehicle.Status);
    }

    [Fact]
    public async Task Another_advisor_cannot_cancel_it()
    {
        var sale = await SoldAsync();
        _h.CurrentUser.UserId = _h.Luis.Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Motivo")));

        Assert.Equal(SaleStatuses.Completed, _h.Sales.Store.Single().Status);
        Assert.Equal(VehicleStatuses.Sold, _h.Vehicles.Store.Single().Status);
    }

    [Fact]
    public async Task An_admin_can_cancel_any_sale()
    {
        var sale = await SoldAsync();
        _h.CurrentUser.UserId = _h.Boss.Id;

        var cancelled = await _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Corrección administrativa"));

        Assert.Equal(SaleStatuses.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task Cancel_requires_a_reason_and_cannot_be_repeated()
    {
        var sale = await SoldAsync();

        await Assert.ThrowsAsync<ValidationException>(() => _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("   ")));
        await Assert.ThrowsAsync<ValidationException>(() =>
            _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto(new string('x', Sale.MaxReasonLength + 1))));

        await _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Motivo"));
        await Assert.ThrowsAsync<DomainException>(() => _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Otra vez")));
        await Assert.ThrowsAsync<NotFoundException>(() => _h.SaleService.CancelAsync(Guid.NewGuid(), new CancelSaleDto("Motivo")));
    }

    [Fact]
    public async Task After_cancelling_the_vehicle_can_be_sold_again()
    {
        var sale = await SoldAsync();
        var vehicle = _h.Vehicles.Store.Single();
        await _h.SaleService.CancelAsync(sale.Id, new CancelSaleDto("Motivo"));
        Assert.True(await _h.Vehicles.TryLockAsync(vehicle.Id, _h.Ana.Id, _h.Time.UtcNow, _h.Time.UtcNow.AddMinutes(-30)));

        var again = await CloseAsync(_h.Clients.Store.Single().Id, vehicle.Id);

        Assert.Equal("VTA-2026-0002", again.SaleNumber);
        Assert.Equal(VehicleStatuses.Sold, vehicle.Status);
    }

    // ---------- Comprobante y consultas ----------

    [Fact]
    public async Task Receipt_has_client_vehicle_amounts_and_advisor()
    {
        var sale = await SoldAsync();

        var receipt = await _h.SaleService.GetReceiptAsync(sale.Id);

        Assert.Equal("VTA-2026-0001", receipt.SaleNumber);
        Assert.Equal("Cliente Uno", receipt.Client.Name);
        Assert.Equal("ZFF296GTB0000001A", receipt.Vehicle.Vin);
        Assert.Null(receipt.QuotationNumber);
        Assert.Equal(320_000m, receipt.TotalAmount);
        Assert.Equal("ana", receipt.AdvisorName);
        Assert.Equal(_h.Time.UtcNow, receipt.IssuedAt);
    }

    [Fact]
    public async Task Get_and_receipt_of_unknown_sale_are_404()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _h.SaleService.GetAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<NotFoundException>(() => _h.SaleService.GetReceiptAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task List_filters_by_status_method_advisor_and_dates()
    {
        var client = _h.AddClient();
        var first = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000001A");
        var second = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000002A");
        var cash = await CloseAsync(client.Id, first.Id);
        await CloseAsync(client.Id, second.Id, PaymentMethods.Financing, 50_000m);
        await _h.SaleService.CancelAsync(cash.Id, new CancelSaleDto("Motivo"));

        Assert.Equal(2, (await _h.SaleService.ListAsync(new SaleListQueryDto())).TotalCount);
        Assert.Equal(1, (await _h.SaleService.ListAsync(new SaleListQueryDto { Status = SaleStatuses.Cancelled })).TotalCount);
        Assert.Equal(1, (await _h.SaleService.ListAsync(new SaleListQueryDto { PaymentMethod = PaymentMethods.Financing })).TotalCount);
        Assert.Equal(2, (await _h.SaleService.ListAsync(new SaleListQueryDto { UserId = _h.Ana.Id })).TotalCount);
        Assert.Equal(0, (await _h.SaleService.ListAsync(new SaleListQueryDto { UserId = _h.Luis.Id })).TotalCount);

        // La venta fue el 10/11 a las 12:00 UTC: "To" incluye todo ese día
        Assert.Equal(2, (await _h.SaleService.ListAsync(new SaleListQueryDto { From = SalesHarness.Today, To = SalesHarness.Today })).TotalCount);
        Assert.Equal(0, (await _h.SaleService.ListAsync(new SaleListQueryDto { From = SalesHarness.Today.AddDays(1) })).TotalCount);
        Assert.Equal(0, (await _h.SaleService.ListAsync(new SaleListQueryDto { To = SalesHarness.Today.AddDays(-1) })).TotalCount);
    }

    [Fact]
    public async Task List_rejects_inverted_dates_and_unknown_filters()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _h.SaleService.ListAsync(
            new SaleListQueryDto { From = SalesHarness.Today.AddDays(1), To = SalesHarness.Today }));
        await Assert.ThrowsAsync<ValidationException>(() => _h.SaleService.ListAsync(new SaleListQueryDto { Status = "RARO" }));
        await Assert.ThrowsAsync<ValidationException>(() => _h.SaleService.ListAsync(new SaleListQueryDto { PaymentMethod = "RARO" }));
        await Assert.ThrowsAsync<ValidationException>(() => _h.SaleService.ListAsync(new SaleListQueryDto { PageSize = 0 }));
    }

    [Fact]
    public async Task Client_history_only_has_that_clients_sales_and_the_route_wins_over_the_filter()
    {
        var one = _h.AddClient("Uno", "AAAA010101AAA");
        var two = _h.AddClient("Dos", "BBBB010101BBB");
        var first = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000001A");
        var second = await _h.AddLockedVehicleAsync(_h.Ana.Id, "ZFF296GTB0000002A");
        await CloseAsync(one.Id, first.Id);
        await CloseAsync(two.Id, second.Id);

        var history = await _h.SaleService.ListByClientAsync(one.Id, new SaleListQueryDto { ClientId = two.Id });

        var item = Assert.Single(history.Items);
        Assert.Equal(one.Id, item.ClientId);
        await Assert.ThrowsAsync<NotFoundException>(() => _h.SaleService.ListByClientAsync(Guid.NewGuid(), new SaleListQueryDto()));
    }
}
