using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// Money from an account that pays a card. It is a transfer: it lowers the account and the debt,
/// and it is not an expense.
/// </summary>
public class CreditCardPayment : UserOwnedEntity
{
    public int CreditCardBalanceId { get; set; }
    public int FromAccountId { get; set; }

    /// <summary>What left the account, in its currency.</summary>
    public decimal AmountDebited { get; set; }

    /// <summary>What was taken off the debt, in the currency of the balance.</summary>
    public decimal AmountCredited { get; set; }

    public DateOnly Date { get; set; }
    public string? Notes { get; set; }

    /// <summary>Checked against the statement of the bank.</summary>
    public bool IsReconciled { get; set; }
}
