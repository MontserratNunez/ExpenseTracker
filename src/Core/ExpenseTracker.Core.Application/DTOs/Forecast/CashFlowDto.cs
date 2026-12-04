namespace ExpenseTracker.Core.Application.DTOs.Forecast;

/// <summary>When the money leaves the day-to-day accounts and cash, month by month (base currency).</summary>
public class CashFlowDto
{
    /// <summary>What the day-to-day accounts and cash have today.</summary>
    public decimal StartBalance { get; set; }

    /// <summary>From the current month (what is left of it) to December of next year.</summary>
    public List<CashFlowMonthDto> Months { get; set; } = new();

    public CashFlowMonthDto? FirstNegative => Months.FirstOrDefault(m => m.Closing < 0);
}

public class CashFlowMonthDto
{
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>The closing balance of the month before (today's balance for the current month).</summary>
    public decimal Opening { get; set; }

    public decimal Income { get; set; }

    /// <summary>Expenses paid from accounts and cash.</summary>
    public decimal Expenses { get; set; }

    public decimal Loans { get; set; }
    public decimal CardPayments { get; set; }
    public decimal Outflows => Expenses + Loans + CardPayments;
    public decimal Closing => Opening + Income - Outflows;
}
