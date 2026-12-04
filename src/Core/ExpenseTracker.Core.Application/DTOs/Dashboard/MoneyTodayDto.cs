using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Dashboard;

/// <summary>The money there really is today (base currency), next to the budget of the month.</summary>
public class MoneyTodayDto
{
    /// <summary>Day-to-day accounts and cash.</summary>
    public decimal Operating { get; set; }

    /// <summary>Savings accounts: shown apart, never counted as available.</summary>
    public decimal Savings { get; set; }

    /// <summary>Everything the cards owe, not only what the statement asks: that money is already spent.</summary>
    public decimal CardDebt { get; set; }

    /// <summary>Part of the debt that is in the last statement and unpaid.</summary>
    public decimal CardAtCut { get; set; }

    /// <summary>Part of the debt that goes in the cycle in course.</summary>
    public decimal CardCycle => CardDebt - CardAtCut;

    /// <summary>Pending of the month that leaves from accounts (what will be charged to a card is not counted here).</summary>
    public decimal Commitments { get; set; }

    public decimal RealAvailable => Operating - CardDebt - Commitments;

    /// <summary>Accounts minus cards minus loans.</summary>
    public decimal NetWorth { get; set; }

    /// <summary>Net worth today minus the one at the end of last month.</summary>
    public decimal NetWorthChange { get; set; }

    /// <summary>False when there is nothing to show yet.</summary>
    public bool HasData { get; set; }

    public List<DashboardCardDto> Cards { get; set; } = new();
}

/// <summary>What one balance of a card asks for.</summary>
public class DashboardCardDto
{
    public int CardId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Currency Currency { get; set; }
    public decimal Debt { get; set; }

    /// <summary>What is left to pay of the last statement.</summary>
    public decimal ToPay { get; set; }

    public decimal ToPayInBase { get; set; }
    public DateOnly DueDate { get; set; }
    public bool DueSoon { get; set; }
    public bool Overdue { get; set; }
}

/// <summary>A recurring expense or income whose date arrived and nobody confirmed.</summary>
public class PendingConfirmationDto
{
    public bool IsIncome { get; set; }

    /// <summary>The recurring expense or the income source.</summary>
    public int SourceId { get; set; }

    public DateOnly OccurrenceDate { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }

    /// <summary>The account it would be confirmed with, or null when it has to be chosen in its page.</summary>
    public int? AccountId { get; set; }

    public string? AccountName { get; set; }
}
