using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Expenses;

public class ExpenseInput
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
    [Display(Name = "Nombre")]
    public string Name { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "999999999999", ErrorMessage = "El monto debe ser mayor que cero.")]
    [Display(Name = "Monto")]
    public decimal Amount { get; set; }

    [Display(Name = "Moneda")]
    public Currency Currency { get; set; } = Currency.DOP;

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione una categoría.")]
    [Display(Name = "Categoría")]
    public int CategoryId { get; set; }

    [Display(Name = "Fecha")]
    public DateOnly Date { get; set; }

    // ----- What it was paid with: always required for a new expense -----

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    /// <summary>The bank account or the cash.</summary>
    public int? AccountId { get; set; }

    /// <summary>The balance of the credit card it is charged to, when it is paid with a card.</summary>
    public int? CreditCardBalanceId { get; set; }

    /// <summary>What the account was charged when its currency is not the one of the purchase. Empty: it is estimated.</summary>
    public decimal? ChargedAmount { get; set; }

    // ----- When it confirms an expected occurrence -----

    public int? RecurringExpenseId { get; set; }
    public DateOnly? OccurrenceDate { get; set; }

    [Display(Name = "Gasto extraordinario")]
    public bool IsExtraordinary { get; set; }

    [Display(Name = "Es una devolución")]
    public bool IsRefund { get; set; }

    [StringLength(500, ErrorMessage = "Las notas no pueden superar {1} caracteres.")]
    [Display(Name = "Notas")]
    public string? Notes { get; set; }
}
