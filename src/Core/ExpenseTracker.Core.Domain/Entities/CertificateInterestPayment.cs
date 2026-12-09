using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

public class CertificateInterestPayment : UserOwnedEntity
{
    public int CertificateId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PaymentDate { get; set; }
    public int Days { get; set; }
    public decimal PrincipalBase { get; set; }

    /// <summary>In percent; the average by days when the rate changed inside the period.</summary>
    public decimal AppliedRate { get; set; }

    public decimal GrossInterest { get; set; }
    public decimal WithholdingRate { get; set; }
    public decimal Withholding { get; set; }
    public decimal NetInterest { get; set; }
    public InterestPayoutMode PayoutMode { get; set; }

    /// <summary>Null when the money was already in the balance declared for the account.</summary>
    public int? IncomeId { get; set; }

    public bool IsAdjusted { get; set; }
}
