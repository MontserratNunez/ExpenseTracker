using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.CreditCards;

public enum CardAlert
{
    /// <summary>The due date is close and the statement is not paid.</summary>
    PaymentSoon = 1,

    /// <summary>The due date passed without covering the statement.</summary>
    PaymentOverdue = 2,

    HighUtilization = 3,

    /// <summary>The debt is above the limit.</summary>
    OverLimit = 4,

    /// <summary>The debt is above the limit and also above what the bank lets it go over.</summary>
    OverAllowance = 5
}

/// <summary>What a card owes in one currency, and where its billing cycle stands today.</summary>
public class CreditCardBalanceDto
{
    public int Id { get; set; }
    public int CreditCardId { get; set; }
    public Currency Currency { get; set; }
    public decimal CreditLimit { get; set; }
    public decimal OverLimitAllowance { get; set; }
    public decimal OpeningBalance { get; set; }
    public DateOnly OpeningDate { get; set; }
    public decimal? AnnualInterestRate { get; set; }
    public decimal? MinimumPaymentPercent { get; set; }

    public decimal Debt { get; set; }
    public decimal Available { get; set; }

    /// <summary>The debt over the limit, as a fraction (0.7 is 70 %).</summary>
    public decimal Utilization { get; set; }

    /// <summary>The cut that closed last.</summary>
    public DateOnly LastStatementDate { get; set; }

    /// <summary>What was owed on that cut.</summary>
    public decimal StatementBalance { get; set; }

    /// <summary>What was paid since that cut.</summary>
    public decimal PaidSinceStatement { get; set; }

    /// <summary>What is left to pay of the statement so no interest is charged.</summary>
    public decimal ToPay { get; set; }

    public DateOnly DueDate { get; set; }
    public decimal? MinimumPayment { get; set; }

    /// <summary>What was charged since the last cut: it is paid with the next statement.</summary>
    public decimal CycleSpending { get; set; }

    public DateOnly NextStatementDate { get; set; }
    public List<CardAlert> Alerts { get; set; } = new();

    /// <summary>Has purchases or payments: it cannot be removed.</summary>
    public bool HasMovements { get; set; }

    /// <summary>The debt in the base currency with today's rate; null when the rate is missing.</summary>
    public decimal? DebtInBase { get; set; }
}

public class CreditCardDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Issuer { get; set; }
    public int StatementDay { get; set; }
    public int DueDay { get; set; }
    public bool NeedsReview { get; set; }
    public bool IsActive { get; set; }
    public List<CreditCardBalanceDto> Balances { get; set; } = new();
    public bool HasMovements => Balances.Any(b => b.HasMovements);
}

public class CreditCardsSummaryDto
{
    /// <summary>All that the active cards owe, in the base currency.</summary>
    public decimal TotalDebtInBase { get; set; }
}

public class CreditCardBalanceInput
{
    /// <summary>Only chosen when the balance is added.</summary>
    public Currency Currency { get; set; } = Currency.DOP;

    [Range(typeof(decimal), "0.01", "999999999999", ErrorMessage = "El límite debe ser mayor que cero.")]
    [Display(Name = "Límite de crédito")]
    public decimal CreditLimit { get; set; }

    [Range(typeof(decimal), "0", "999999999999", ErrorMessage = "El sobregiro no puede ser negativo.")]
    [Display(Name = "Sobregiro permitido")]
    public decimal OverLimitAllowance { get; set; }

    [Range(typeof(decimal), "0", "999999999999", ErrorMessage = "La deuda inicial no puede ser negativa.")]
    [Display(Name = "Deuda actual")]
    public decimal OpeningBalance { get; set; }

    [Display(Name = "Fecha de la deuda")]
    public DateOnly OpeningDate { get; set; }

    [Range(typeof(decimal), "0", "1000", ErrorMessage = "La tasa no es válida.")]
    [Display(Name = "Tasa anual (%)")]
    public decimal? AnnualInterestRate { get; set; }

    [Range(typeof(decimal), "0", "100", ErrorMessage = "El porcentaje no es válido.")]
    [Display(Name = "Pago mínimo (%)")]
    public decimal? MinimumPaymentPercent { get; set; }
}

public class CreditCardInput
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
    [Display(Name = "Nombre")]
    public string Name { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "El emisor no puede superar {1} caracteres.")]
    [Display(Name = "Emisor")]
    public string? Issuer { get; set; }

    [Range(1, 28, ErrorMessage = "El día de corte va de 1 a 28.")]
    [Display(Name = "Día de corte")]
    public int StatementDay { get; set; } = 15;

    [Range(1, 28, ErrorMessage = "El día límite de pago va de 1 a 28.")]
    [Display(Name = "Día límite de pago")]
    public int DueDay { get; set; } = 5;

    public bool IsActive { get; set; } = true;

    /// <summary>One per currency. Editing matches them by currency: a new one is added, a missing one is removed if it has no movements.</summary>
    public List<CreditCardBalanceInput> Balances { get; set; } = new();
}

public class CreditCardPaymentInput
{
    public int CreditCardBalanceId { get; set; }
    public int FromAccountId { get; set; }

    /// <summary>What leaves the account, in its currency.</summary>
    public decimal AmountDebited { get; set; }

    /// <summary>What is taken off the debt, in the currency of the balance. Ignored when the account and the balance share the currency.</summary>
    public decimal AmountCredited { get; set; }

    public DateOnly Date { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Interest, a fee or an insurance that the bank charged: a real expense in "Costos financieros".</summary>
public class CardChargeInput
{
    public int CreditCardBalanceId { get; set; }

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
    public string Name { get; set; } = "Intereses";

    public decimal Amount { get; set; }
    public DateOnly Date { get; set; }
    public string? Notes { get; set; }
}

public enum CardMovementKind
{
    Opening = 1,
    Purchase = 2,
    Charge = 3,
    Refund = 4,
    Payment = 5
}

public class CardMovementDto
{
    public DateOnly Date { get; set; }
    public CardMovementKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>What it does to the debt, in the currency of the balance: purchases and charges add, refunds and payments take off.</summary>
    public decimal Amount { get; set; }

    /// <summary>The expense or the payment; 0 for the opening debt.</summary>
    public int MovementId { get; set; }

    /// <summary>For a payment from another currency: what left the account and the rate the bank applied.</summary>
    public decimal? AmountDebited { get; set; }
    public Currency? AccountCurrency { get; set; }
    public decimal? RateApplied { get; set; }
    public string? AccountName { get; set; }
}

/// <summary>The movements of one billing cycle: the days after the previous cut up to this cut.</summary>
public class CardCycleDto
{
    public int BalanceId { get; set; }
    public Currency Currency { get; set; }

    /// <summary>The cut that closes this cycle (the next one when it is the current cycle).</summary>
    public DateOnly StatementDate { get; set; }

    public DateOnly PreviousStatementDate { get; set; }
    public DateOnly DueDate { get; set; }

    /// <summary>The cycle still open: its cut has not arrived.</summary>
    public bool IsCurrent { get; set; }

    public bool HasPrevious { get; set; }

    /// <summary>Newest first.</summary>
    public List<CardMovementDto> Movements { get; set; } = new();

    public decimal Charged => Movements.Where(m => m.Kind is CardMovementKind.Purchase or CardMovementKind.Charge).Sum(m => m.Amount);
    public decimal Paid => -Movements.Where(m => m.Kind == CardMovementKind.Payment).Sum(m => m.Amount);
}
