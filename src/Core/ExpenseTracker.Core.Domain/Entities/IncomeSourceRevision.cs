using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

public class IncomeSourceRevision : UserOwnedEntity
{
    public int IncomeSourceId { get; set; }

    /// <summary>Always day 1: a change applies to whole months.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Gross: before any deduction.</summary>
    public decimal Amount { get; set; }

    /// <summary>SFS and AFP are withheld.</summary>
    public bool AppliesSocialSecurity { get; set; }

    public bool AppliesIncomeTax { get; set; }

    /// <summary>Other fixed payroll discounts per month (DOP). They do not change the tax base.</summary>
    public decimal OtherDeductionsMonthly { get; set; }

    /// <summary>Quincenal only: the two days of the month it is paid.</summary>
    public int FirstPayDay { get; set; } = 15;
    public int SecondPayDay { get; set; } = 30;

    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    public string? Note { get; set; }
}
