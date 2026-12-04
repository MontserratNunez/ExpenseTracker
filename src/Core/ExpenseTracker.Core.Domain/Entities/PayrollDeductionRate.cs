using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// Share of the worker and salary cap of SFS or AFP from a date. Global reference data: the app only reads it and a
/// database administrator adds new rows.
/// </summary>
public class PayrollDeductionRate
{
    public int Id { get; set; }
    public PayrollDeductionCode Code { get; set; }

    /// <summary>0.0304 is 3.04 %.</summary>
    public decimal EmployeeRate { get; set; }

    public decimal MonthlySalaryCap { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public string? LegalReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
}
