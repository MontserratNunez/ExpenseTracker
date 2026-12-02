using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>Money moved between two accounts of the user. It is not an expense.</summary>
public class Transfer : UserOwnedEntity
{
    public int FromAccountId { get; set; }
    public int ToAccountId { get; set; }

    /// <summary>In the currency of the source account.</summary>
    public decimal AmountFrom { get; set; }

    /// <summary>In the currency of the destination account (equal to <see cref="AmountFrom"/> when both are the same).</summary>
    public decimal AmountTo { get; set; }

    public DateOnly Date { get; set; }
    public string? Description { get; set; }
}
