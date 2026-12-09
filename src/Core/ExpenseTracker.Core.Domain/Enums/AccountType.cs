namespace ExpenseTracker.Core.Domain.Enums;

/// <summary>Where the money physically is.</summary>
public enum AccountType
{
    Bank = 1,
    Cash = 2,
    Certificate = 3
}

/// <summary>What the account is for: the day to day, or keeping money aside.</summary>
public enum AccountPurpose
{
    Operating = 1,
    Savings = 2
}
