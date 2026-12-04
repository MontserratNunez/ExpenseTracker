using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>A real expense: it already happened. What is merely expected is a <see cref="RecurringExpense"/>.</summary>
public class Expense : UserOwnedEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The amount of the purchase, in <see cref="Currency"/>.</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; }
    public decimal AmountInBase { get; set; }

    /// <summary>The rate used to get <see cref="AmountInBase"/>.</summary>
    public decimal ExchangeRateUsed { get; set; } = 1m;

    public DateOnly Date { get; set; }
    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    // ----- Where the money came from -----

    public PaymentMethod PaymentMethod { get; set; }

    /// <summary>The bank account or the cash it was paid from.</summary>
    public int? AccountId { get; set; }

    /// <summary>The credit card balance it was charged to .</summary>
    public int? CreditCardBalanceId { get; set; }

    /// <summary>What the account was charged, in its own currency, when it is not the currency of the purchase.</summary>
    public decimal? ChargedAmount { get; set; }

    // ----- Where it came from -----

    /// <summary>Set when the expense confirms an occurrence of a recurring expense.</summary>
    public int? RecurringExpenseId { get; set; }

    /// <summary>The date the occurrence was expected, whatever date it was finally paid.</summary>
    public DateOnly? OccurrenceDate { get; set; }

    /// <summary>A one-off (a repair, a trip): not used to estimate future months.</summary>
    public bool IsExtraordinary { get; set; }

    /// <summary>A refund: it gives money back to the account and lowers the spending.</summary>
    public bool IsRefund { get; set; }

    public string? Notes { get; set; }

    /// <summary>Checked against the statement of the bank.</summary>
    public bool IsReconciled { get; set; }

    /// <summary>Counts for the month: a refund lowers the spending.</summary>
    public decimal SignedAmountInBase => IsRefund ? -AmountInBase : AmountInBase;

    /// <summary>What it does to the balance of its account, in the account's currency.</summary>
    public decimal AccountEffect => (IsRefund ? 1m : -1m) * (ChargedAmount ?? Amount);

    /// <summary>What it does to the debt of its card, in the currency of the card balance (a refund lowers it).</summary>
    public decimal CardEffect => (IsRefund ? -1m : 1m) * (ChargedAmount ?? Amount);
}
