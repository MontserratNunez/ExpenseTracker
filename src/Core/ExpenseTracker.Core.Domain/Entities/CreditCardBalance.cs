using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>What a card owes in one currency, with its own limit. A card has one per currency.</summary>
public class CreditCardBalance : UserOwnedEntity
{
    public int CreditCardId { get; set; }
    public Currency Currency { get; set; }
    public decimal CreditLimit { get; set; }

    /// <summary>What the bank lets the card go over its limit.</summary>
    public decimal OverLimitAllowance { get; set; }

    /// <summary>What was owed when the card was registered.</summary>
    public decimal OpeningBalance { get; set; }

    public DateOnly OpeningDate { get; set; }
    public decimal? AnnualInterestRate { get; set; }
    public decimal? MinimumPaymentPercent { get; set; }
}
