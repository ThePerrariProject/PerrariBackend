namespace Perrari.Domain.Entities.Ventas;

public static class FinancingCalculator
{
    public const int MaxTermMonths = 120;

    public static decimal AmountToFinance(decimal totalAmount, decimal downPayment)
        => Math.Max(totalAmount - downPayment, 0m);

    public static decimal? MonthlyPayment(decimal totalAmount, decimal downPayment, int termMonths, decimal annualRatePercent)
    {
        if (termMonths <= 0)
            return null;

        var financed = AmountToFinance(totalAmount, downPayment);
        if (financed == 0m)
            return 0m;

        if (annualRatePercent <= 0m)
            return Math.Round(financed / termMonths, 2, MidpointRounding.AwayFromZero);

        var monthlyRate = (double)annualRatePercent / 100d / 12d;
        var factor = monthlyRate / (1d - Math.Pow(1d + monthlyRate, -termMonths));
        return Math.Round(financed * (decimal)factor, 2, MidpointRounding.AwayFromZero);
    }
}