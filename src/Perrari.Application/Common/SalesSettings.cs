namespace Perrari.Application.Common;

/// <summary>Configuración del módulo (appsettings: sección "Sales").</summary>
public class SalesSettings
{
    public const string SectionName = "Sales";

    /// <summary>Tasa anual en porcentaje (12 = 12 %). Con 0 la mensualidad es el monto a financiar entre los meses.</summary>
    public decimal AnnualInterestRate { get; init; }

    /// <summary>Días de vigencia de una cotización cuando no se indica la fecha.</summary>
    public int QuotationValidDays { get; init; } = 15;
}
