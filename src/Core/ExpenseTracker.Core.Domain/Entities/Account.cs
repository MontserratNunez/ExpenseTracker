using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// A bank account or cash. Only an alias is kept: never an account number or holder data.
/// Its balance is not stored: it is the opening balance plus its movements.
/// </summary>
public class Account : UserOwnedEntity
{
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public AccountPurpose Purpose { get; set; }
    public Currency Currency { get; set; }
    public decimal OpeningBalance { get; set; }
    public DateOnly OpeningDate { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Created by the data migration with a balance of zero: its real balance has not been confirmed yet.</summary>
    public bool NeedsBalanceReview { get; set; }
}
