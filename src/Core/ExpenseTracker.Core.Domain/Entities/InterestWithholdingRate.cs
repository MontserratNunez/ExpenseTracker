namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>Reference data (schema "ref"), read only for the app.</summary>
public class InterestWithholdingRate
{
    public int Id { get; set; }

    /// <summary>0.10 is 10 %.</summary>
    public decimal Rate { get; set; }

    public DateOnly EffectiveFrom { get; set; }
    public string? LegalReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
}
