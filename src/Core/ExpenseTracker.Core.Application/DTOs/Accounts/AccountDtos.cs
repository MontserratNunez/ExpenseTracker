using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Accounts;

public class AccountDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public AccountPurpose Purpose { get; set; }
    public Currency Currency { get; set; }
    public decimal OpeningBalance { get; set; }
    public DateOnly OpeningDate { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Balance today, in the currency of the account.</summary>
    public decimal Balance { get; set; }

    /// <summary>Balance in the base currency with today's rate; null when the rate is missing.</summary>
    public decimal? BalanceInBase { get; set; }

    /// <summary>Has transfers or adjustments: it can be deactivated but not deleted.</summary>
    public bool HasMovements { get; set; }

    public bool NeedsBalanceReview { get; set; }
}

public class AccountInput
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
    [Display(Name = "Nombre")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Only chosen when the account is created.</summary>
    public AccountType AccountType { get; set; } = AccountType.Bank;

    public AccountPurpose Purpose { get; set; } = AccountPurpose.Operating;

    /// <summary>Only chosen when the account is created.</summary>
    public Currency Currency { get; set; } = Currency.DOP;

    /// <summary>Only chosen when the account is created: later it is explained with adjustments.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>Only chosen when the account is created.</summary>
    public DateOnly OpeningDate { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Money available now, in the base currency.</summary>
public class AccountsSummaryDto
{
    public decimal Operating { get; set; }
    public decimal Savings { get; set; }
    public decimal Total => Operating + Savings;
}

public enum StatementKind
{
    Opening = 1,
    TransferIn = 2,
    TransferOut = 3,
    Adjustment = 4,
    Income = 5,
    Expense = 6,
    Refund = 7,
    CardPayment = 8,
    DebtPayment = 9
}

/// <summary>One line of the statement of an account, with the balance after it.</summary>
public class StatementLineDto
{
    public DateOnly Date { get; set; }
    public StatementKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Signed, in the currency of the account.</summary>
    public decimal Amount { get; set; }

    public decimal BalanceAfter { get; set; }

    /// <summary>Id of the transfer or the adjustment; 0 for the opening balance.</summary>
    public int MovementId { get; set; }

    /// <summary>For a transfer between currencies: what the other account sent or got, and its currency.</summary>
    public decimal? OtherAmount { get; set; }

    public Currency? OtherCurrency { get; set; }
}

public enum StatementFilter
{
    All = 0,
    Transfers = 1,
    Adjustments = 2,
    Incomes = 3,
    Expenses = 4,
    CardPayments = 5,
    DebtPayments = 6
}

public class StatementDto
{
    public AccountDto Account { get; set; } = new();

    /// <summary>Newest first.</summary>
    public List<StatementLineDto> Lines { get; set; } = new();
}

public class TransferInput
{
    public int FromAccountId { get; set; }
    public int ToAccountId { get; set; }

    /// <summary>In the currency of the source account.</summary>
    public decimal AmountFrom { get; set; }

    /// <summary>In the currency of the destination account. Ignored when both accounts share the currency.</summary>
    public decimal AmountTo { get; set; }

    public DateOnly Date { get; set; }
    public string? Description { get; set; }
}

public class AdjustmentInput
{
    public int AccountId { get; set; }

    /// <summary>Positive adds money, negative takes it out.</summary>
    public decimal Amount { get; set; }

    public DateOnly Date { get; set; }
    public string Reason { get; set; } = string.Empty;
}
