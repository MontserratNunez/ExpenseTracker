using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Expenses;

public class RecurringExpenseDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public int CategoryId { get; set; }
    public PaymentMethod DefaultPaymentMethod { get; set; }
    public int? DefaultAccountId { get; set; }
    public bool AutoConfirm { get; set; }
    public bool IsActive { get; set; }

    /// <summary>The next expected date that is not confirmed or skipped; null when it has ended.</summary>
    public DateOnly? NextDate { get; set; }
}

public class RecurringExpenseInput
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

    [Display(Name = "Frecuencia")]
    public Frequency Frequency { get; set; } = Frequency.Monthly;

    [Display(Name = "Primera ocurrencia")]
    public DateOnly StartDate { get; set; }

    [Display(Name = "Fin (opcional)")]
    public DateOnly? EndDate { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione una categoría.")]
    [Display(Name = "Categoría")]
    public int CategoryId { get; set; }

    public PaymentMethod DefaultPaymentMethod { get; set; } = PaymentMethod.Cash;
    public int? DefaultAccountId { get; set; }

    [Display(Name = "Confirmar automáticamente")]
    public bool AutoConfirm { get; set; }

    [Display(Name = "Activo")]
    public bool IsActive { get; set; } = true;
}
