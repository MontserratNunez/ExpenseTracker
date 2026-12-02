using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

public class Goal : UserOwnedEntity
{
    public string Name { get; set; } = string.Empty;
    public decimal TargetAmount { get; set; }
    public GoalPeriod Period { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public GoalTrackingMode TrackingMode { get; set; } = GoalTrackingMode.MonthlySavings;

    /// <summary>Bootstrap Icons name chosen by the user from the curated list. Null shows a default icon.</summary>
    public string? Icon { get; set; }
    public bool IsActive { get; set; } = true;
}
