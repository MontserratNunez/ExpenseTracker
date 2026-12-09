using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>One term of a financial certificate. The money is in an account of type Certificate.</summary>
public class Certificate : UserOwnedEntity
{
    public int AccountId { get; set; }
    public string? Institution { get; set; }

    /// <summary>When this term began.</summary>
    public decimal InitialAmount { get; set; }

    public int TermMonths { get; set; }
    public DateOnly OpeningDate { get; set; }
    public DateOnly MaturityDate { get; set; }

    /// <summary>Only when the bank defines its effective rate in another way. Never used to calculate interest.</summary>
    public decimal? BankEffectiveAnnualRate { get; set; }

    public List<CertificateRate> Rates { get; set; } = new();
    public InterestPaymentFrequency PaymentFrequency { get; set; } = InterestPaymentFrequency.Monthly;
    public InterestPayoutMode PayoutMode { get; set; } = InterestPayoutMode.Reinvest;
    public int? PayoutAccountId { get; set; }
    public DayCountBasis DayCountBasis { get; set; } = DayCountBasis.Actual360;
    public bool AdjustToBusinessDay { get; set; } = true;
    public bool WithholdingApplies { get; set; } = true;
    public bool AutoRenew { get; set; }

    /// <summary>Renewed by itself with the previous rate: the user has to confirm the one of the bank.</summary>
    public bool RateNeedsConfirmation { get; set; }

    public CertificateStatus Status { get; set; } = CertificateStatus.Active;
    public int? RenewedFromCertificateId { get; set; }
    public DateOnly? ClosedDate { get; set; }

    // An existing certificate registered "from today": where the calculation starts.
    public DateOnly? TrackedFrom { get; set; }
    public decimal? OpeningPrincipal { get; set; }
    public decimal PriorInterest { get; set; }

    public List<CertificateInterestPayment> Payments { get; set; } = new();

    public decimal StartPrincipal => OpeningPrincipal ?? InitialAmount;
    public DateOnly StartDate => TrackedFrom ?? OpeningDate;
}
