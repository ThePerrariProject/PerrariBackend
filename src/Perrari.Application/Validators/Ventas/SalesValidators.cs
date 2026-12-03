using FluentValidation;
using Perrari.Application.DTOs.Ventas;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Application.Validators.Ventas;

public static class SalesRulesValidation
{
    public static IRuleBuilderOptions<T, decimal?> MustBeOptionalDownPayment<T>(this IRuleBuilder<T, decimal?> rule)
        => rule.Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0m).WithMessage("El enganche no puede ser negativo.")
            .PrecisionScale(12, 2, false).WithMessage("El enganche admite hasta 10 enteros y 2 decimales.");

    public static IRuleBuilderOptions<T, int> MustBeValidTerm<T>(this IRuleBuilder<T, int> rule)
        => rule.InclusiveBetween(0, FinancingCalculator.MaxTermMonths)
            .WithMessage($"El plazo debe estar entre 0 (contado) y {FinancingCalculator.MaxTermMonths} meses.");

    public static IRuleBuilderOptions<T, int> MustBeValidPage<T>(this IRuleBuilder<T, int> rule)
        => rule.GreaterThanOrEqualTo(1).WithMessage("La página debe ser 1 o mayor.");

    public static IRuleBuilderOptions<T, int> MustBeValidPageSize<T>(this IRuleBuilder<T, int> rule)
        => rule.InclusiveBetween(1, 100).WithMessage("El tamaño de página debe estar entre 1 y 100.");
}

public class SimulateQuotationDtoValidator : AbstractValidator<SimulateQuotationDto>
{
    public SimulateQuotationDtoValidator()
    {
        RuleFor(x => x.VehicleId).NotEmpty().WithMessage("Seleccione el vehículo.");
        RuleFor(x => x.DownPayment).MustBeOptionalDownPayment();
        RuleFor(x => x.TermMonths).MustBeValidTerm();
    }
}

public class CreateQuotationDtoValidator : AbstractValidator<CreateQuotationDto>
{
    public CreateQuotationDtoValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage("Seleccione el cliente.");
        RuleFor(x => x.VehicleId).NotEmpty().WithMessage("Seleccione el vehículo.");
        RuleFor(x => x.DownPayment).MustBeOptionalDownPayment();
        RuleFor(x => x.TermMonths).MustBeValidTerm();
        // La fecha de vigencia se compara con el reloj del servicio, no aquí
    }
}

public class QuotationListQueryDtoValidator : AbstractValidator<QuotationListQueryDto>
{
    public QuotationListQueryDtoValidator()
    {
        RuleFor(x => x.Page).MustBeValidPage();
        RuleFor(x => x.PageSize).MustBeValidPageSize();
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("La búsqueda no puede superar los 100 caracteres.");
        RuleFor(x => x.Status).Must(s => s is null || QuotationStatuses.All.Contains(s))
            .WithMessage("El estado del filtro no es válido.");
    }
}

public class CloseSaleDtoValidator : AbstractValidator<CloseSaleDto>
{
    public CloseSaleDtoValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage("Seleccione el cliente.");
        RuleFor(x => x.VehicleId).NotEmpty().WithMessage("Seleccione el vehículo.");
        RuleFor(x => x.QuotationId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("La cotización no es válida.");
        RuleFor(x => x.PaymentMethod).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Seleccione el método de pago.")
            .Must(m => PaymentMethods.All.Contains(m))
            .WithMessage("El método de pago no es válido. Use CASH, TRANSFER, FINANCING o CARD.");
        RuleFor(x => x.DownPayment).MustBeOptionalDownPayment();
    }
}

public class CancelSaleDtoValidator : AbstractValidator<CancelSaleDto>
{
    public CancelSaleDtoValidator()
    {
        RuleFor(x => x.Reason).Cascade(CascadeMode.Stop)
            .Must(r => !string.IsNullOrWhiteSpace(r)).WithMessage("Indique el motivo de la cancelación.")
            .Must(r => r.Trim().Length <= Sale.MaxReasonLength)
            .WithMessage($"El motivo no puede superar los {Sale.MaxReasonLength} caracteres.");
    }
}

public class SaleListQueryDtoValidator : AbstractValidator<SaleListQueryDto>
{
    public SaleListQueryDtoValidator()
    {
        RuleFor(x => x.Page).MustBeValidPage();
        RuleFor(x => x.PageSize).MustBeValidPageSize();
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("La búsqueda no puede superar los 100 caracteres.");
        RuleFor(x => x.Status).Must(s => s is null || SaleStatuses.All.Contains(s))
            .WithMessage("El estado del filtro no es válido.");
        RuleFor(x => x.PaymentMethod).Must(m => m is null || PaymentMethods.All.Contains(m))
            .WithMessage("El método de pago del filtro no es válido.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.From <= x.To)
            .OverridePropertyName("To").WithMessage("La fecha inicial no puede ser posterior a la final.");
    }
}
