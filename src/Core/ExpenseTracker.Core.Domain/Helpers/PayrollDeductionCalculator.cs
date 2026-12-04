using System.Globalization;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>The deductions of one month, in DOP.</summary>
public class PayrollDeductionResult
{
    public decimal GrossMonthly { get; set; }
    public decimal Sfs { get; set; }
    public decimal Afp { get; set; }

    /// <summary>Gross minus SFS and AFP: the base of the income tax.</summary>
    public decimal TaxableMonthly { get; set; }

    public decimal Isr { get; set; }
    public decimal OtherDeductions { get; set; }
    public decimal NetMonthly { get; set; }

    /// <summary>(SFS + AFP + ISR) / gross.</summary>
    public decimal EffectiveRate { get; set; }

    public decimal SfsRate { get; set; }
    public decimal AfpRate { get; set; }
    public DateOnly? RatesEffectiveFrom { get; set; }
    public DateOnly? ScaleEffectiveFrom { get; set; }

    /// <summary>Set when the month is older than the rates or the scale loaded.</summary>
    public string? Warning { get; set; }
}

/// <summary>Monthly withholding as the DGII and the TSS calculate it. No data access.</summary>
public static class PayrollDeductionCalculator
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public static PayrollDeductionResult Calculate(
        decimal gross, bool socialSecurity, bool incomeTax, decimal otherDeductions, PayrollTables tables, DateOnly month)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var result = new PayrollDeductionResult { GrossMonthly = gross, OtherDeductions = otherDeductions };

        if (socialSecurity)
        {
            var sfs = tables.RateFor(PayrollDeductionCode.SFS, month);
            var afp = tables.RateFor(PayrollDeductionCode.AFP, month);
            if (sfs is not null)
            {
                result.Sfs = Round(Math.Min(gross, sfs.MonthlySalaryCap) * sfs.EmployeeRate);
                result.SfsRate = sfs.EmployeeRate;
                result.RatesEffectiveFrom = sfs.EffectiveFrom;
            }

            if (afp is not null)
            {
                result.Afp = Round(Math.Min(gross, afp.MonthlySalaryCap) * afp.EmployeeRate);
                result.AfpRate = afp.EmployeeRate;
                result.RatesEffectiveFrom ??= afp.EffectiveFrom;
            }
        }

        result.TaxableMonthly = gross - result.Sfs - result.Afp;

        if (incomeTax)
        {
            var scale = tables.ScaleFor(month);
            result.ScaleEffectiveFrom = scale.FirstOrDefault()?.EffectiveFrom;

            // The yearly income is not rounded before applying the scale.
            var annual = result.TaxableMonthly * 12m;
            var step = scale.FirstOrDefault(b => annual > b.FromAmount && (b.ToAmount is null || annual <= b.ToAmount));
            if (step is not null)
                result.Isr = Round((step.FixedAmount + (annual - step.FromAmount) * step.Rate) / 12m);
        }

        result.NetMonthly = gross - result.Sfs - result.Afp - result.Isr - otherDeductions;
        result.EffectiveRate = gross > 0 ? (result.Sfs + result.Afp + result.Isr) / gross : 0m;

        var late = new[] { result.RatesEffectiveFrom, result.ScaleEffectiveFrom }.Where(d => d > month).Max();
        if (late is { } used)
            result.Warning = $"Tasas de deducción no disponibles para {month.ToString("MMMM yyyy", Culture)}; se usaron las de {used.ToString("MMMM yyyy", Culture)}.";

        return result;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
