using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Debts;

public class DebtPaymentInput
{
    [Display(Name = "Tipo")]
    public DebtPaymentKind Kind { get; set; } = DebtPaymentKind.Installment;

    /// <summary>The account the money leaves, in the currency of the debt.</summary>
    public int? FromAccountId { get; set; }

    [Range(typeof(decimal), "0.01", "999999999999", ErrorMessage = "El monto debe ser mayor que cero.")]
    [Display(Name = "Monto")]
    public decimal Amount { get; set; }

    [Display(Name = "Fecha")]
    public DateOnly Date { get; set; }

    /// <summary>What the bank says was interest. Empty: it is calculated. Only for installments.</summary>
    public decimal? InterestPortion { get; set; }

    /// <summary>Insurance, late fees or commissions inside the installment. Only for installments.</summary>
    public decimal OtherCharges { get; set; }

    [StringLength(500, ErrorMessage = "Las notas no pueden superar {1} caracteres.")]
    [Display(Name = "Notas")]
    public string? Notes { get; set; }
}

/// <summary>The split of an installment as the bank's statement says it. The principal is what is left of the amount.</summary>
public class DebtPaymentSplitInput
{
    public decimal InterestPortion { get; set; }
    public decimal OtherCharges { get; set; }
}
