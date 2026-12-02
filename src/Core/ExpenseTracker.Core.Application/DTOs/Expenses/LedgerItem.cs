using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Expenses;

/// <summary>Spent: money that already left. Pending: committed for a later date of the month, or expected and not confirmed.</summary>
public enum LedgerStatus
{
    Spent = 1,
    Pending = 2
}

public enum LedgerSource
{
    /// <summary>A real expense that is not an occurrence of a recurring one.</summary>
    OneTimeExpense = 1,

    /// <summary>A real expense that confirmed an occurrence (spent), or an occurrence still expected (pending).</summary>
    RecurringExpense = 2,

    DebtPayment = 3,
    DebtInstallment = 4
}

/// <summary>One movement of a month (rule 5.2). Used by Expenses, Dashboard, Plan and Forecast.</summary>
public class LedgerItem
{
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
    public LedgerSource Source { get; set; }
    public LedgerStatus Status { get; set; }

    /// <summary>
    /// Id of the real Expense, of the Debt for debt items, or of the RecurringExpense when
    /// <see cref="IsExpected"/> (an occurrence that is not an expense yet).
    /// </summary>
    public int SourceId { get; set; }

    /// <summary>Null for virtual categories such as "Deudas".</summary>
    public int? CategoryId { get; set; }

    public string CategoryName { get; set; } = string.Empty;
    public string CategoryColor { get; set; } = "#6C757D";

    /// <summary>Bootstrap Icons name of the category. Null when the category has none.</summary>
    public string? CategoryIcon { get; set; }

    /// <summary>Original amount and currency (negative for a refund).</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; }

    /// <summary>Amount in the base currency (negative for a refund).</summary>
    public decimal AmountInBase { get; set; }

    /// <summary>Only for expected occurrences.</summary>
    public Frequency? Frequency { get; set; }

    public string? Notes { get; set; }

    // ----- Origin -----

    public PaymentMethod PaymentMethod { get; set; }
    public int? AccountId { get; set; }
    public int? CreditCardBalanceId { get; set; }
    public bool IsRefund { get; set; }
    public bool IsExtraordinary { get; set; }

    // ----- Occurrences of a recurring expense -----

    /// <summary>The template, for a real expense that confirmed an occurrence and for an expected one.</summary>
    public int? RecurringExpenseId { get; set; }

    public DateOnly? OccurrenceDate { get; set; }

    /// <summary>Scheduled or ToConfirm for an expected occurrence; null for everything that already happened.</summary>
    public OccurrenceState? State { get; set; }

    /// <summary>An occurrence that nobody confirmed yet: it is not an expense and moves no balance.</summary>
    public bool IsExpected => State is OccurrenceState.Scheduled or OccurrenceState.ToConfirm;

    public bool IsRecurring => Source == LedgerSource.RecurringExpense;

    /// <summary>Debt items cannot be edited from the expenses page.</summary>
    public bool IsReadOnly => Source is LedgerSource.DebtPayment or LedgerSource.DebtInstallment;
}
