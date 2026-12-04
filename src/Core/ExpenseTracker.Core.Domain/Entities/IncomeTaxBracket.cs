namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>One step of the yearly income tax scale. The steps with the same date make the scale. Read only for the app.</summary>
public class IncomeTaxBracket
{
    public int Id { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public int Order { get; set; }

    /// <summary>Lower limit, not included.</summary>
    public decimal FromAmount { get; set; }

    /// <summary>Upper limit, included; null when there is none.</summary>
    public decimal? ToAmount { get; set; }

    public decimal Rate { get; set; }
    public decimal FixedAmount { get; set; }
    public string? LegalReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
}
