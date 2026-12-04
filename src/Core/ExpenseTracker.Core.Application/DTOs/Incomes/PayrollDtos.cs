using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.DTOs.Incomes;

public class PayrollPreviewDto
{
    public PayrollDeductionResult Current { get; set; } = new();

    /// <summary>The first later date whose rates or scale give another net.</summary>
    public DateOnly? NextChange { get; set; }

    public decimal NextNet { get; set; }
}

public class SourcePayrollDto
{
    public string Name { get; set; } = string.Empty;
    public bool AppliesIncomeTax { get; set; }
    public PayrollDeductionResult Payroll { get; set; } = new();
}

public class MonthDeductionsDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Gross { get; set; }
    public decimal Sfs { get; set; }
    public decimal Afp { get; set; }
    public decimal Isr { get; set; }
    public decimal Other { get; set; }
    public decimal Total => Sfs + Afp + Isr + Other;
}
