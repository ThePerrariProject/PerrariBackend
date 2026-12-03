using FluentValidation;
using FluentValidation.Results;

namespace Perrari.Application.Common;

internal static class SalesRules
{
    public static DateOnly Today(DateTime utcNow) => DateOnly.FromDateTime(utcNow);

    public static ValidationException FieldError(string field, string message)
        => new(new[] { new ValidationFailure(field, message) });

    public static decimal ResolveQuotationDownPayment(decimal? requested, int termMonths, decimal totalAmount)
    {
        if (termMonths == 0)
            return totalAmount;

        var down = requested ?? 0m;
        if (down < 0 || down >= totalAmount)
            throw FieldError("DownPayment", "Con plazo, el enganche debe ser de cero a menos que el precio del vehículo.");

        return down;
    }
}
