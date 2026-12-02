using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// A template for an expense that repeats (Netflix, the light bill). Its occurrences are only expected:
/// each one becomes a real <see cref="Expense"/> when it is confirmed.
/// </summary>
public class RecurringExpense : UserOwnedEntity
{
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    // ----- What confirming proposes -----

    public PaymentMethod DefaultPaymentMethod { get; set; }
    public int? DefaultAccountId { get; set; }
    public int? DefaultCreditCardBalanceId { get; set; }

    /// <summary>Confirmed by itself when its date arrives (a subscription charged to the card).</summary>
    public bool AutoConfirm { get; set; }

    public bool IsActive { get; set; } = true;
}
