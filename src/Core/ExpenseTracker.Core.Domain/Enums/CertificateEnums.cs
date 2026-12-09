namespace ExpenseTracker.Core.Domain.Enums;

/// <summary>The value is the number of months between payments.</summary>
public enum InterestPaymentFrequency
{
    Monthly = 1,
    Quarterly = 3,
    SemiAnnual = 6,
    AtMaturity = 99
}

public enum InterestPayoutMode
{
    Reinvest = 1,
    PayToAccount = 2
}

public enum DayCountBasis
{
    Actual360 = 1,
    Actual365 = 2
}

public enum CertificateStatus
{
    Active = 1,
    Matured = 2,
    Renewed = 3,
    Liquidated = 4,
    CancelledEarly = 5
}

public enum IncomeKind
{
    OneTime = 1,
    Salary = 2,
    Interest = 3
}
