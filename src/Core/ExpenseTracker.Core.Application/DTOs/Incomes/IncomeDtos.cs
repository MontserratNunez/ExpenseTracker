using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Incomes;

/// <summary>An income that arrived in an account.</summary>
public class IncomeDto
{
    public int Id { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public decimal AmountInBase { get; set; }
    public DateOnly Date { get; set; }
    public int AccountId { get; set; }
    public int? IncomeSourceId { get; set; }
    public DateOnly? OccurrenceDate { get; set; }

    public IncomeDeductionMode DeductionMode { get; set; }
    public IncomeDeductionsInput? Deductions { get; set; }
}

/// <summary>Gross and discounts of one payment, in the currency it is received in.</summary>
public class IncomeDeductionsInput
{
    public decimal Gross { get; set; }
    public decimal Sfs { get; set; }
    public decimal Afp { get; set; }
    public decimal Isr { get; set; }
    public decimal Other { get; set; }

    public decimal Net => Gross - Sfs - Afp - Isr - Other;
}

public class IncomeInput
{
    [Required(ErrorMessage = "La descripción es obligatoria.")]
    [StringLength(200, ErrorMessage = "La descripción no puede superar {1} caracteres.")]
    [Display(Name = "Descripción")]
    public string Description { get; set; } = string.Empty;

    /// <summary>In the currency of the account it enters: the account decides it.</summary>
    [Range(typeof(decimal), "0.01", "999999999999", ErrorMessage = "El monto debe ser mayor que cero.")]
    [Display(Name = "Monto")]
    public decimal Amount { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Elige la cuenta donde entró.")]
    [Display(Name = "Cuenta de destino")]
    public int AccountId { get; set; }

    [Display(Name = "Fecha")]
    public DateOnly Date { get; set; }

    /// <summary>When it confirms an occurrence of a recurring source.</summary>
    public int? IncomeSourceId { get; set; }

    public DateOnly? OccurrenceDate { get; set; }

    /// <summary>Only when the user adjusts to the pay slip: the amount is then their net.</summary>
    public IncomeDeductionsInput? Deductions { get; set; }
}

/// <summary>An occurrence of a recurring source that has not been confirmed or skipped.</summary>
public class ExpectedIncomeDto
{
    public int IncomeSourceId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>The expected date.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Of the revision in force that month, in its own currency.</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; }
    public decimal AmountInBase { get; set; }

    /// <summary>Null when nothing is withheld. <see cref="Amount"/> is the net.</summary>
    public IncomeDeductionsInput? Deductions { get; set; }

    public int? DefaultAccountId { get; set; }

    /// <summary>The source confirms it by itself when its date arrives.</summary>
    public bool AutoConfirm { get; set; }

    /// <summary>Scheduled or ToConfirm.</summary>
    public OccurrenceState State { get; set; }
}
