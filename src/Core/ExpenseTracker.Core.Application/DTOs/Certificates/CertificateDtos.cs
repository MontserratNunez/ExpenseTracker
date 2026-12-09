using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.DTOs.Certificates;

public class CertificateInput
{
    public string Name { get; set; } = string.Empty;
    public string? Institution { get; set; }
    public Currency Currency { get; set; } = Currency.DOP;
    public decimal InitialAmount { get; set; }

    /// <summary>The account the money comes from; null when the user already had the certificate.</summary>
    public int? SourceAccountId { get; set; }

    public DateOnly OpeningDate { get; set; }
    public int TermMonths { get; set; } = 12;

    /// <summary>Null: opening plus term, moved to a business day.</summary>
    public DateOnly? MaturityDate { get; set; }

    public decimal AnnualRate { get; set; }
    public decimal? BankEffectiveAnnualRate { get; set; }
    public InterestPaymentFrequency PaymentFrequency { get; set; } = InterestPaymentFrequency.Monthly;
    public InterestPayoutMode PayoutMode { get; set; } = InterestPayoutMode.Reinvest;
    public int? PayoutAccountId { get; set; }
    public DayCountBasis DayCountBasis { get; set; } = DayCountBasis.Actual360;
    public bool AdjustToBusinessDay { get; set; } = true;
    public bool WithholdingApplies { get; set; } = true;
    public bool AutoRenew { get; set; }

    /// <summary>Existing certificate with past payments: false starts from today with the two values below.</summary>
    public bool GenerateHistory { get; set; } = true;

    public decimal CurrentBalance { get; set; }
    public decimal InterestEarned { get; set; }
}

public class CertificateEditInput
{
    public string Name { get; set; } = string.Empty;
    public string? Institution { get; set; }
    public DateOnly MaturityDate { get; set; }
    public bool AutoRenew { get; set; }
    public decimal? BankEffectiveAnnualRate { get; set; }
}

public class CertificatePreviewDto
{
    public DateOnly MaturityDate { get; set; }
    public decimal EffectiveRate { get; set; }
    public decimal WithholdingRate { get; set; }
    public DateOnly? FirstPayment { get; set; }
    public decimal NetAtMaturity { get; set; }
    public decimal FinalBalance { get; set; }

    /// <summary>Payment dates that already passed.</summary>
    public int PastPayments { get; set; }
}

public class CertificatePaymentDto
{
    public int Id { get; set; }
    public DateOnly PaymentDate { get; set; }
    public int Days { get; set; }
    public decimal PrincipalBase { get; set; }
    public decimal Gross { get; set; }
    public decimal Withholding { get; set; }
    public decimal Net { get; set; }
    public InterestPayoutMode PayoutMode { get; set; }
    public bool IsAdjusted { get; set; }
}

public class CertificateRateDto
{
    public DateOnly EffectiveFrom { get; set; }
    public decimal AnnualRate { get; set; }
    public decimal EffectiveRate { get; set; }
    public string? Note { get; set; }
}

public class CertificateTermDto
{
    public DateOnly OpeningDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public decimal InitialAmount { get; set; }
    public decimal Gross { get; set; }
    public CertificateStatus Status { get; set; }
}

/// <summary>The current term of a certificate account with everything that is shown about it.</summary>
public class CertificateDto
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Institution { get; set; }
    public Currency Currency { get; set; }
    public CertificateStatus Status { get; set; }
    public DateOnly OpeningDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public int TermMonths { get; set; }
    public decimal InitialAmount { get; set; }
    public decimal Balance { get; set; }

    public decimal AccruedGross { get; set; }
    public decimal AccruedNet { get; set; }
    public decimal EarnedGross { get; set; }
    public decimal EarnedWithholding { get; set; }
    public decimal EarnedNet { get; set; }

    public DateOnly? NextPaymentDate { get; set; }
    public decimal NextPaymentGross { get; set; }
    public decimal NextPaymentNet { get; set; }

    public decimal AnnualRate { get; set; }

    /// <summary>Calculated: annual rate less the withholding.</summary>
    public decimal EffectiveRate { get; set; }

    public decimal? BankEffectiveAnnualRate { get; set; }
    public decimal WithholdingRate { get; set; }

    public InterestPaymentFrequency PaymentFrequency { get; set; }
    public InterestPayoutMode PayoutMode { get; set; }
    public int? PayoutAccountId { get; set; }
    public string? PayoutAccountName { get; set; }
    public DayCountBasis DayCountBasis { get; set; }
    public bool AutoRenew { get; set; }
    public bool RateNeedsConfirmation { get; set; }

    public decimal ProjectedNet { get; set; }
    public decimal ProjectedBalance { get; set; }
    public decimal AnnualizedNetReturn { get; set; }
    public int DaysToMaturity { get; set; }
    public int TermProgressPercent { get; set; }
    public bool CanDelete { get; set; }

    public List<CertificatePaymentDto> Payments { get; set; } = new();
    public List<CertificatePeriod> Projection { get; set; } = new();
    public List<CertificateRateDto> Rates { get; set; } = new();
    public List<CertificateTermDto> PreviousTerms { get; set; } = new();
}

public class RateChangePreviewDto
{
    public decimal NextGrossBefore { get; set; }
    public decimal NextGrossAfter { get; set; }
    public decimal EffectiveBefore { get; set; }
    public decimal EffectiveAfter { get; set; }
}

public enum CertificateNoticeKind
{
    InterestSoon = 1,
    MaturesSoon = 2,
    Matured = 3,
    ConfirmRate = 4
}

public class CertificateNoticeDto
{
    public CertificateNoticeKind Kind { get; set; }
    public int AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public decimal Rate { get; set; }
    public Currency Currency { get; set; }
}

/// <summary>Money a certificate is expected to send out of it.</summary>
public class CertificateCashDto
{
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }

    /// <summary>Null for the money of a maturity: the account is chosen then.</summary>
    public int? AccountId { get; set; }
}

public class CertificateYieldDto
{
    public string Name { get; set; } = string.Empty;
    public int Month { get; set; }
    public Currency Currency { get; set; }
    public decimal Gross { get; set; }
    public decimal Withholding { get; set; }
    public decimal Net { get; set; }
    public decimal AnnualizedNetReturn { get; set; }
}
