using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>What an account had, or a card owed, at the end of a closed month (in its own currency).</summary>
public class AccountMonthBalance : UserOwnedEntity
{
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>Set for an account; otherwise <see cref="CreditCardBalanceId"/> is.</summary>
    public int? AccountId { get; set; }

    public int? CreditCardBalanceId { get; set; }
    public decimal Balance { get; set; }
}
