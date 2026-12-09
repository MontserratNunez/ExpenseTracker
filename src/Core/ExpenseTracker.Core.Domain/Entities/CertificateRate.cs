using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>Annual rate in force from a date. The first one starts on the opening date.</summary>
public class CertificateRate : UserOwnedEntity
{
    public int CertificateId { get; set; }
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>In percent: 7.90.</summary>
    public decimal AnnualRate { get; set; }

    public string? Note { get; set; }
}
