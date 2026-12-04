using Perrari.Domain.Common;
using Perrari.Domain.Exceptions;

namespace Perrari.Domain.Entities.Ventas;

public class Quotation : BaseEntity, IAuditable
{
    private Quotation() { }

    public string QuotationNumber { get; private set; } = default!;
    public Guid ClientId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal DownPayment { get; private set; }
    public int TermMonths { get; private set; }
    public DateOnly ValidUntil { get; private set; }
    public string Status { get; private set; } = QuotationStatuses.Active;
    public DateTime CreatedAt { get; private set; }

    public static Quotation Create(
        string quotationNumber, Guid clientId, Guid vehicleId, Guid userId,
        decimal totalAmount, decimal downPayment, int termMonths, DateOnly validUntil, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(quotationNumber))
            throw new DomainException("El folio de la cotizacion es obligatorio");
        if (clientId == Guid.Empty || vehicleId == Guid.Empty || userId == Guid.Empty)
            throw new DomainException("La cotizacion necesita un cliente, vehiculo y asesor");
        if (totalAmount <= 0)
            throw new DomainException("El monto total debe ser mayor a 0");
        if (termMonths < 0 || termMonths > FinancingCalculator.MaxTermMonths)
            throw new DomainException($"El plazo debe de estar entre 0 y {FinancingCalculator.MaxTermMonths} meses");

        if (termMonths == 0)
            downPayment = totalAmount;
        else if (downPayment < 0 || downPayment >= totalAmount)
            throw new DomainException("Con plazo, el enganche debe ser de cero a menos que el monto total");

        if (validUntil < DateOnly.FromDateTime(now))
            throw new DomainException("La vigencia no puede estar en el pasado");

        return new Quotation
        {
            QuotationNumber = quotationNumber.Trim(),
            ClientId = clientId,
            VehicleId = vehicleId,
            UserId = userId,
            TotalAmount = totalAmount,
            DownPayment = downPayment,
            TermMonths = termMonths,
            ValidUntil = validUntil,
            Status = QuotationStatuses.Active,
            CreatedAt = now
        };
    }

    public string EffectiveStatus(DateOnly today)
        => Status == QuotationStatuses.Active && ValidUntil < today ? QuotationStatuses.Expired : Status;

    /// <summary>Null si sirve; si no, el motivo en español.</summary>
    public string? UnusableReason(DateOnly today) => EffectiveStatus(today) switch
    {
        QuotationStatuses.Active => null,
        QuotationStatuses.Accepted => "La cotización ya se usó en una venta.",
        QuotationStatuses.Cancelled => "La cotización está cancelada.",
        _ => "La cotización ya venció."
    };

    public void Cancel(DateOnly today)
    {
        if (UnusableReason(today) is { } reason)
            throw new DomainException(reason);

        Status = QuotationStatuses.Cancelled;
    }

    public void Accept(DateOnly today)
    {
        if (UnusableReason(today) is { } reason)
            throw new DomainException(reason);

        Status = QuotationStatuses.Accepted;
    }
}