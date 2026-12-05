namespace Perrari.Domain.Entities.Ventas;

public static class QuotationStatuses
{
    public const string Active = "ACTIVE";
    public const string Accepted = "ACCEPTED";
    public const string Expired = "EXPIRED";
    public const string Cancelled = "CANCELLED";

    public static readonly IReadOnlyList<string> All = [Active, Accepted, Expired, Cancelled];
}

public static class SaleStatuses
{
    public const string Completed = "COMPLETED";
    public const string PendingPayment = "PENDING_PAYMENT";
    public const string Cancelled = "CANCELLED";

    public static readonly IReadOnlyList<string> All = [Completed, PendingPayment, Cancelled];
}

public static class PaymentMethods
{
    public const string Cash = "CASH";
    public const string Transfer = "TRANSFER";
    public const string Financing = "FINANCING";
    public const string Card = "CARD";

    public static readonly IReadOnlyList<string> All = [Cash, Transfer, Financing, Card];
}

public static class DocumentNumbers
{
    public const string QuotationPrefix = "COT";
    public const string SalePrefix = "VTA";

    /// <summary>Parte fija del folio de un año. Ej. "VTA-2026-".</summary>
    public static string Prefix(string kind, int year) => $"{kind}-{year}-";

    /// <summary>Folio completo. Ej. "VTA-2026-0001". Pasado el 9999 el número simplemente crece.</summary>
    public static string Format(string kind, int year, int sequence) => $"{Prefix(kind, year)}{sequence:0000}";
}
