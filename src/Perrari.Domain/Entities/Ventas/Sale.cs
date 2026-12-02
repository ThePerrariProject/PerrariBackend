using Perrari.Domain.Common;
using Perrari.Domain.Exceptions;

namespace Perrari.Domain.Entities.Ventas;

public class Sale : BaseEntity, IAuditable
{
    public const int MaxReasonLength = 500;

    private Sale() { }

    public string SaleNumber { get; private set; } = default!;
    public Guid? QuotationId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal DownPayment { get; private set; }
    public string PaymentMethod { get; private set; } = default!;
    public DateTime SaleDate { get; private set; }
    public string Status { get; private set; } = SaleStatuses.Completed;
    public string? CancellationReason { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>Lo que falta por cobrar. No es columna: se calcula.</summary>
    public decimal BalanceDue => TotalAmount - DownPayment;

    /// <summary>
    /// Con FINANCING el enganche va de 0 a menos que el total y la venta queda PENDING_PAYMENT.
    /// Con cualquier otro método se paga todo: el enganche es el total y la venta queda COMPLETED.
    /// </summary>
    public static Sale Create(
        string saleNumber, Guid? quotationId, Guid clientId, Guid vehicleId, Guid userId,
        decimal totalAmount, decimal downPayment, string paymentMethod, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(saleNumber))
            throw new DomainException("El folio de la venta es obligatorio.");
        if (clientId == Guid.Empty || vehicleId == Guid.Empty || userId == Guid.Empty)
            throw new DomainException("La venta necesita cliente, vehículo y asesor.");
        if (totalAmount <= 0)
            throw new DomainException("El monto total debe ser mayor a cero.");
        if (!PaymentMethods.All.Contains(paymentMethod))
            throw new DomainException("El método de pago no es válido. Use CASH, TRANSFER, FINANCING o CARD.");

        string status;
        if (paymentMethod == PaymentMethods.Financing)
        {
            if (downPayment < 0 || downPayment >= totalAmount)
                throw new DomainException("Con financiamiento, el enganche debe ser de cero a menos que el monto total.");
            status = SaleStatuses.PendingPayment;
        }
        else
        {
            downPayment = totalAmount;
            status = SaleStatuses.Completed;
        }

        return new Sale
        {
            SaleNumber = saleNumber.Trim(),
            QuotationId = quotationId,
            ClientId = clientId,
            VehicleId = vehicleId,
            UserId = userId,
            TotalAmount = totalAmount,
            DownPayment = downPayment,
            PaymentMethod = paymentMethod,
            SaleDate = now,
            Status = status,
            CreatedAt = now
        };
    }

    public void Cancel(string reason)
    {
        if (Status == SaleStatuses.Cancelled)
            throw new DomainException("La venta ya está cancelada.");

        var trimmed = (reason ?? "").Trim();
        if (trimmed.Length == 0)
            throw new DomainException("Indique el motivo de la cancelación.");
        if (trimmed.Length > MaxReasonLength)
            throw new DomainException($"El motivo no puede superar los {MaxReasonLength} caracteres.");

        Status = SaleStatuses.Cancelled;
        CancellationReason = trimmed;
    }
}
