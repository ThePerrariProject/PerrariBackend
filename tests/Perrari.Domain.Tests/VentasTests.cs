using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Ventas;
using Xunit;
using Perrari.Domain.Exceptions;
using Xunit;

namespace Perrari.Domain.Tests;

public class FinancingCalculatorTests
{
    [Fact]
    public void Monthly_payment_uses_the_french_system()
    {
        // 100,000 a 12 meses con 12 % anual (1 % mensual) = 8,884.88
        Assert.Equal(8_884.88m, FinancingCalculator.MonthlyPayment(150_000m, 50_000m, 12, 12m));
    }

    [Fact]
    public void Without_rate_it_is_the_financed_amount_divided_by_the_months()
        => Assert.Equal(8_333.33m, FinancingCalculator.MonthlyPayment(150_000m, 50_000m, 12, 0m));

    [Fact]
    public void Cash_purchase_has_no_monthly_payment()
        => Assert.Null(FinancingCalculator.MonthlyPayment(150_000m, 150_000m, 0, 12m));

    [Fact]
    public void Nothing_to_finance_is_zero()
        => Assert.Equal(0m, FinancingCalculator.MonthlyPayment(150_000m, 150_000m, 12, 12m));

    [Fact]
    public void Amount_to_finance_is_never_negative()
    {
        Assert.Equal(100_000m, FinancingCalculator.AmountToFinance(150_000m, 50_000m));
        Assert.Equal(0m, FinancingCalculator.AmountToFinance(100m, 500m));
    }
}

public class DocumentNumbersTests
{
    [Fact]
    public void Folios_are_padded_to_four_digits()
    {
        Assert.Equal("COT-2026-0001", DocumentNumbers.Format(DocumentNumbers.QuotationPrefix, 2026, 1));
        Assert.Equal("VTA-2026-0042", DocumentNumbers.Format(DocumentNumbers.SalePrefix, 2026, 42));
        Assert.Equal("VTA-2026-12345", DocumentNumbers.Format(DocumentNumbers.SalePrefix, 2026, 12345));
        Assert.Equal("VTA-2026-", DocumentNumbers.Prefix(DocumentNumbers.SalePrefix, 2026));
    }
}

public class QuotationTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 11, 10);
    private static readonly Guid Client = Guid.NewGuid();
    private static readonly Guid VehicleId = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();

    private static Quotation Financed(DateOnly? validUntil = null)
        => Quotation.Create("COT-2026-0001", Client, VehicleId, User, 320_000m, 100_000m, 24, validUntil ?? Today.AddDays(15), Now);

    [Fact]
    public void Create_starts_active_with_the_given_amounts()
    {
        var q = Financed();
        Assert.Equal(QuotationStatuses.Active, q.Status);
        Assert.Equal(100_000m, q.DownPayment);
        Assert.Equal(24, q.TermMonths);
    }

    [Fact]
    public void Cash_quotation_forces_down_payment_to_the_total()
    {
        var q = Quotation.Create("COT-2026-0002", Client, VehicleId, User, 320_000m, 0m, 0, Today, Now);
        Assert.Equal(320_000m, q.DownPayment);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(320_000)]
    [InlineData(400_000)]
    public void Financed_quotation_rejects_a_bad_down_payment(int down)
        => Assert.Throws<DomainException>(() =>
            Quotation.Create("COT-2026-0003", Client, VehicleId, User, 320_000m, down, 12, Today, Now));

    [Fact]
    public void Create_rejects_zero_total_bad_term_and_past_validity()
    {
        Assert.Throws<DomainException>(() => Quotation.Create("C", Client, VehicleId, User, 0m, 0m, 12, Today, Now));
        Assert.Throws<DomainException>(() => Quotation.Create("C", Client, VehicleId, User, 100m, 0m, 121, Today, Now));
        Assert.Throws<DomainException>(() => Quotation.Create("C", Client, VehicleId, User, 100m, 0m, -1, Today, Now));
        Assert.Throws<DomainException>(() => Quotation.Create("C", Client, VehicleId, User, 100m, 0m, 12, Today.AddDays(-1), Now));
    }

    [Fact]
    public void Valid_until_today_is_still_usable_and_tomorrow_it_is_expired()
    {
        var q = Financed(Today);
        Assert.Equal(QuotationStatuses.Active, q.EffectiveStatus(Today));
        Assert.Null(q.UnusableReason(Today));
        Assert.Equal(QuotationStatuses.Expired, q.EffectiveStatus(Today.AddDays(1)));
        Assert.NotNull(q.UnusableReason(Today.AddDays(1)));
    }

    [Fact]
    public void Cancel_and_accept_only_work_on_a_usable_quotation()
    {
        var cancelled = Financed();
        cancelled.Cancel(Today);
        Assert.Equal(QuotationStatuses.Cancelled, cancelled.Status);
        Assert.Throws<DomainException>(() => cancelled.Accept(Today));
        Assert.Throws<DomainException>(() => cancelled.Cancel(Today));

        var accepted = Financed();
        accepted.Accept(Today);
        Assert.Equal(QuotationStatuses.Accepted, accepted.Status);
        Assert.Throws<DomainException>(() => accepted.Cancel(Today));

        var expired = Financed(Today);
        Assert.Throws<DomainException>(() => expired.Accept(Today.AddDays(2)));
    }
}

public class SaleTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Client = Guid.NewGuid();
    private static readonly Guid VehicleId = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();

    private static Sale New(string method, decimal down = 0m)
        => Sale.Create("VTA-2026-0001", null, Client, VehicleId, User, 320_000m, down, method, Now);

    [Theory]
    [InlineData(PaymentMethods.Cash)]
    [InlineData(PaymentMethods.Transfer)]
    [InlineData(PaymentMethods.Card)]
    public void Non_financed_sale_is_paid_in_full_and_completed(string method)
    {
        var s = New(method, 5m);
        Assert.Equal(SaleStatuses.Completed, s.Status);
        Assert.Equal(320_000m, s.DownPayment);
        Assert.Equal(0m, s.BalanceDue);
    }

    [Fact]
    public void Financed_sale_is_pending_payment_with_a_balance()
    {
        var s = New(PaymentMethods.Financing, 100_000m);
        Assert.Equal(SaleStatuses.PendingPayment, s.Status);
        Assert.Equal(220_000m, s.BalanceDue);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(320_000)]
    public void Financed_sale_rejects_a_bad_down_payment(int down)
        => Assert.Throws<DomainException>(() => New(PaymentMethods.Financing, down));

    [Fact]
    public void Create_rejects_unknown_method_and_zero_total()
    {
        Assert.Throws<DomainException>(() => New("BITCOIN"));
        Assert.Throws<DomainException>(() => Sale.Create("V", null, Client, VehicleId, User, 0m, 0m, PaymentMethods.Cash, Now));
    }

    [Fact]
    public void Cancel_requires_a_reason_and_only_works_once()
    {
        var s = New(PaymentMethods.Cash);
        Assert.Throws<DomainException>(() => s.Cancel("   "));
        Assert.Throws<DomainException>(() => s.Cancel(new string('x', Sale.MaxReasonLength + 1)));

        s.Cancel("  El cliente se arrepintió  ");
        Assert.Equal(SaleStatuses.Cancelled, s.Status);
        Assert.Equal("El cliente se arrepintió", s.CancellationReason);
        Assert.Throws<DomainException>(() => s.Cancel("otra vez"));
    }
}

public class VehicleReturnToStockTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    private static Vehicle NewVehicle()
        => Vehicle.Create("ZFF296GTB0000001A", "Ferrari", "296 GTB", 2025, "Rosso", 250_000m, 320_000m, null, Guid.NewGuid(), Now);

    [Fact]
    public void A_sold_vehicle_goes_back_to_available()
    {
        var v = NewVehicle();
        v.MarkAsSold(Now);

        v.ReturnToStock(Now.AddHours(1));

        Assert.Equal(VehicleStatuses.Available, v.Status);
        Assert.Equal(Now.AddHours(1), v.UpdatedAt);
    }

    [Fact]
    public void A_vehicle_that_is_not_sold_cannot_return_to_stock()
        => Assert.Throws<DomainException>(() => NewVehicle().ReturnToStock(Now));
}
