using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Incomes;

public class IncomeSourceInput
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
    [Display(Name = "Nombre")]
    public string Name { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "999999999999", ErrorMessage = "El monto debe ser mayor que cero.")]
    [Display(Name = "Monto")]
    public decimal Amount { get; set; }

    public bool AppliesSocialSecurity { get; set; }
    public bool AppliesIncomeTax { get; set; }
    public decimal OtherDeductionsMonthly { get; set; }

    /// <summary>Quincenal only: the two days of the month it is paid.</summary>
    public int FirstPayDay { get; set; } = 15;
    public int SecondPayDay { get; set; } = 30;

    [Display(Name = "Moneda")]
    public Currency Currency { get; set; } = Currency.DOP;

    [Display(Name = "Frecuencia")]
    public Frequency Frequency { get; set; } = Frequency.Monthly;

    [Display(Name = "Fecha de inicio")]
    public DateOnly StartDate { get; set; }

    [Display(Name = "Fecha de fin")]
    public DateOnly? EndDate { get; set; }

    [Display(Name = "Activa")]
    public bool IsActive { get; set; } = true;

    /// <summary>Where the income is expected to arrive.</summary>
    public int? DefaultAccountId { get; set; }

    [Display(Name = "Confirmar automáticamente")]
    public bool AutoConfirm { get; set; }

    /// <summary>Edits only: month from which a new amount, currency or frequency applies (null = this month).</summary>
    public DateOnly? ChangeFrom { get; set; }

    public string? ChangeNote { get; set; }

    /// <summary>The user accepted that the edit changes past months (start, end or "active").</summary>
    public bool ConfirmPastChanges { get; set; }
}
