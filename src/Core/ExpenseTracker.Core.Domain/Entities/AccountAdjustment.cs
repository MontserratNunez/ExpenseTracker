using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// A correction so the balance matches the bank or the wallet. A balance is never written directly:
/// it is explained with its movements, and this is the one that explains a difference.
/// </summary>
public class AccountAdjustment : UserOwnedEntity
{
    public int AccountId { get; set; }

    /// <summary>Positive or negative.</summary>
    public decimal Amount { get; set; }

    public DateOnly Date { get; set; }
    public string Reason { get; set; } = string.Empty;

    /// <summary>Checked against the statement of the bank.</summary>
    public bool IsReconciled { get; set; }
}
