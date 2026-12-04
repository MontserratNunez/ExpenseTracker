using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Incomes;

public class IncomeSourceDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    // Values in force this month (or the first ones, for a source that has not started).
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; }
    public bool AppliesSocialSecurity { get; set; }
    public bool AppliesIncomeTax { get; set; }
    public decimal OtherDeductionsMonthly { get; set; }

    /// <summary>Quincenal only: the two days of the month it is paid.</summary>
    public int FirstPayDay { get; set; } = 15;
    public int SecondPayDay { get; set; } = 30;

    /// <summary>What is left of <see cref="Amount"/> after the deductions of this month, in the same currency.</summary>
    public decimal NetAmount { get; set; }

    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; }

    public int? DefaultAccountId { get; set; }
    public bool AutoConfirm { get; set; }

    /// <summary>The first change scheduled after the values shown, if any.</summary>
    public IncomeRevisionDto? NextRevision { get; set; }

    /// <summary>History of the source, oldest first.</summary>
    public List<IncomeRevisionDto> Revisions { get; set; } = new();
}

public class IncomeRevisionDto
{
    public DateOnly EffectiveFrom { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; }
    public string? Note { get; set; }
    public bool AppliesSocialSecurity { get; set; }
    public bool AppliesIncomeTax { get; set; }
    public decimal OtherDeductionsMonthly { get; set; }

    /// <summary>Quincenal only: the two days of the month it is paid.</summary>
    public int FirstPayDay { get; set; } = 15;
    public int SecondPayDay { get; set; } = 30;
}

public class IncomeOccurrenceDto
{
    public int SourceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public decimal AmountInBase { get; set; }
    public IncomeDeductionsInput? Deductions { get; set; }
}
