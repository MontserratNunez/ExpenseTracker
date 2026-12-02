namespace ExpenseTracker.Core.Domain.Enums;

public enum GoalTrackingMode
{
    /// <summary>Sum of what was saved each month of the period (income minus used).</summary>
    MonthlySavings = 1,

    /// <summary>Growth of the balance of the linked savings accounts.</summary>
    AccountBalance = 2
}
