using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>The picture of a month taken when it was reviewed and closed.</summary>
public class MonthClose : UserOwnedEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Income { get; set; }
    public decimal GrossIncome { get; set; }
    public decimal Deductions { get; set; }
    public decimal Used { get; set; }
    public decimal Saved { get; set; }
    public decimal SavingsTarget { get; set; }
    public int? BudgetPlanId { get; set; }
    public decimal NetWorth { get; set; }
    public DateTime ClosedAtUtc { get; set; }

    /// <summary>Something of the month was changed after closing it.</summary>
    public bool IsReopened { get; set; }
}
