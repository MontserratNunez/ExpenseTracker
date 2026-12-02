using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>An occurrence the user said does not apply that time, so it is not asked for again.</summary>
public class SkippedOccurrence : UserOwnedEntity
{
    /// <summary>Exactly one of the two is set.</summary>
    public int? RecurringExpenseId { get; set; }

    public int? IncomeSourceId { get; set; }

    public DateOnly OccurrenceDate { get; set; }
}
