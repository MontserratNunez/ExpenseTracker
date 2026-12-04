using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Forecast;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>The monthly estimate of the variable spending of a category.</summary>
public class VariableRate
{
    public decimal Monthly { get; init; }
    public VariableBasis Basis { get; init; }
}

/// <summary>The expected spending split by where it is paid from (base currency).</summary>
public class EstimatedSpending
{
    /// <summary>Variable spending per category according to the history.</summary>
    public Dictionary<int, VariableRate> History { get; } = new();

    /// <summary>What leaves accounts and cash, keyed by the first day of the month.</summary>
    public Dictionary<DateOnly, decimal> FromAccounts { get; } = new();

    public List<CardPurchase> CardPurchases { get; } = new();
    public List<CreditCardDto> Cards { get; init; } = new();
}
