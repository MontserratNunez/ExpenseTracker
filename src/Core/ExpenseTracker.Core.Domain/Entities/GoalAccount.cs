using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>A savings account whose growth counts toward a goal.</summary>
public class GoalAccount : UserOwnedEntity
{
    public int GoalId { get; set; }
    public int AccountId { get; set; }
}
