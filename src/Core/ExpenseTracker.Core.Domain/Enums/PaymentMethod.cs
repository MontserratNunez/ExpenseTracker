namespace ExpenseTracker.Core.Domain.Enums;

/// <summary>What an expense was paid with.</summary>
public enum PaymentMethod
{
    /// <summary>Only for data from before the origin existed. The screens never offer it.</summary>
    Unspecified = 0,
    BankAccount = 1,
    Cash = 2,
    CreditCard = 3
}

/// <summary>A recurring item is expected until it is confirmed (or skipped); only what is confirmed moves a balance.</summary>
public enum OccurrenceState
{
    /// <summary>Its date has not arrived.</summary>
    Scheduled = 1,

    /// <summary>Its date arrived and nobody confirmed it yet.</summary>
    ToConfirm = 2,

    Confirmed = 3,
    Skipped = 4
}
