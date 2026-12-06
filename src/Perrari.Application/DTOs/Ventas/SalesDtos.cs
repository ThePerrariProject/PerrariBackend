using Perrari.Domain.Entities.Ventas;

namespace Perrari.Application.DTOs.Ventas;

// ---------- Cotizaciones ----------

/// <summary>Simula sin guardar. El precio sale del vehículo. Plazo 0 = contado.</summary>
public record SimulateQuotationDto(Guid VehicleId, decimal? DownPayment, int TermMonths);

public record QuotationSimulationDto(
    Guid VehicleId,
    decimal TotalAmount,
    decimal DownPayment,
    decimal AmountToFinance,
    int TermMonths,
    decimal? MonthlyPayment,
    decimal AnnualInterestRate);

/// <summary>ValidUntil es opcional: por defecto hoy más Sales:QuotationValidDays.</summary>
public record CreateQuotationDto(Guid ClientId, Guid VehicleId, decimal? DownPayment, int TermMonths, DateOnly? ValidUntil);

public record QuotationListItemDto(
    Guid Id,
    string QuotationNumber,
    Guid ClientId,
    string ClientName,
    Guid VehicleId,
    string VehicleVin,
    string VehicleBrand,
    string VehicleModel,
    decimal TotalAmount,
    decimal DownPayment,
    int TermMonths,
    DateOnly ValidUntil,
    string Status,
    DateTime CreatedAt);

public record QuotationDetailDto(
    Guid Id,
    string QuotationNumber,
    Guid ClientId,
    string ClientName,
    string ClientRfc,
    Guid VehicleId,
    string VehicleVin,
    string VehicleBrand,
    string VehicleModel,
    int VehicleYear,
    string? VehicleColor,
    Guid UserId,
    string? AdvisorName,
    decimal TotalAmount,
    decimal DownPayment,
    decimal AmountToFinance,
    int TermMonths,
    decimal? MonthlyPayment,
    decimal AnnualInterestRate,
    DateOnly ValidUntil,
    string Status,
    DateTime CreatedAt);

public class QuotationListQueryDto
{
    /// <summary>Texto a buscar en folio, nombre o RFC del cliente y VIN.</summary>
    public string? Search { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>ACTIVE, ACCEPTED, EXPIRED o CANCELLED. Las activas con vigencia pasada cuentan como EXPIRED.</summary>
    public string? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// ---------- Ventas ----------

/// <summary>
/// El monto total sale de la cotización (si hay) o del precio del vehículo; no lo manda el cliente.
/// DownPayment solo importa con FINANCING (por defecto 0); con otros métodos se paga todo.
/// </summary>
public record CloseSaleDto(Guid ClientId, Guid VehicleId, Guid? QuotationId, string PaymentMethod, decimal? DownPayment);

public record CancelSaleDto(string Reason);

public record SaleListItemDto(
    Guid Id,
    string SaleNumber,
    DateTime SaleDate,
    Guid ClientId,
    string ClientName,
    Guid VehicleId,
    string VehicleVin,
    string VehicleBrand,
    string VehicleModel,
    Guid AdvisorId,
    string? AdvisorName,
    string PaymentMethod,
    decimal TotalAmount,
    decimal DownPayment,
    string Status);

public record SaleDetailDto(
    Guid Id,
    string SaleNumber,
    DateTime SaleDate,
    Guid ClientId,
    string ClientName,
    string ClientRfc,
    Guid VehicleId,
    string VehicleVin,
    string VehicleBrand,
    string VehicleModel,
    int VehicleYear,
    string? VehicleColor,
    Guid AdvisorId,
    string? AdvisorName,
    Guid? QuotationId,
    string? QuotationNumber,
    string PaymentMethod,
    decimal TotalAmount,
    decimal DownPayment,
    decimal BalanceDue,
    string Status,
    string? CancellationReason,
    DateTime CreatedAt);

public record ReceiptClientDto(string Name, string Rfc, string Phone, string Email);

public record ReceiptVehicleDto(string Vin, string Brand, string Model, int Year, string? Color);

/// <summary>Todo lo que el frontend necesita para mostrar o imprimir el comprobante comercial.</summary>
public record SaleReceiptDto(
    string SaleNumber,
    DateTime SaleDate,
    string Status,
    ReceiptClientDto Client,
    ReceiptVehicleDto Vehicle,
    string? QuotationNumber,
    string PaymentMethod,
    decimal TotalAmount,
    decimal DownPayment,
    decimal BalanceDue,
    string? AdvisorName,
    DateTime IssuedAt);

public class SaleListQueryDto
{
    /// <summary>Texto a buscar en folio, nombre o RFC del cliente y VIN.</summary>
    public string? Search { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? UserId { get; set; }
    public string? Status { get; set; }
    public string? PaymentMethod { get; set; }
    /// <summary>Fechas (yyyy-MM-dd) en UTC, ambas incluidas.</summary>
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
