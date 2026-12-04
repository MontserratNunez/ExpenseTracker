using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.DTOs.Reports;

/// <summary>Every report of one month or one year (base currency).</summary>
public class ReportsDto
{
    public int Year { get; set; }

    /// <summary>Null for the whole year.</summary>
    public int? Month { get; set; }

    /// <summary>What was used in the period: the same figure as "Usado" in Inicio.</summary>
    public decimal Used { get; set; }

    public decimal PreviousUsed { get; set; }
    public decimal Income { get; set; }

    public List<SpendingRowDto> Categories { get; set; } = new();

    /// <summary>What the banks charged, apart from the categories.</summary>
    public List<SpendingRowDto> FinancialCosts { get; set; } = new();

    public List<OriginRowDto> Origins { get; set; } = new();
    public DebtCostDto DebtCost { get; set; } = new();
    public List<SavingsRowDto> Savings { get; set; } = new();
    public List<NetWorthRowDto> NetWorth { get; set; } = new();
    public List<ExchangeDifferenceDto> ExchangeDifferences { get; set; } = new();
}

public class SpendingRowDto
{
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal PercentOfTotal { get; set; }
    public decimal Previous { get; set; }
    public decimal Change => Amount - Previous;
}

public class OriginRowDto
{
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal PercentOfTotal { get; set; }
}

public class DebtCostDto
{
    public decimal LoanInterest { get; set; }
    public decimal LoanCharges { get; set; }
    public decimal LoanPrincipal { get; set; }
    public decimal CardCosts { get; set; }
    public decimal TotalCost => LoanInterest + LoanCharges + CardCosts;

    /// <summary>Null without income.</summary>
    public decimal? PercentOfIncome { get; set; }
}

public class SavingsRowDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Income { get; set; }
    public decimal Used { get; set; }
    public decimal Saved => Income - Used;
    public decimal? RatePercent => Income > 0 ? Math.Round(Saved / Income * 100m, 1) : null;

    /// <summary>The reserve of the plan in force that month; null without one.</summary>
    public decimal? Target { get; set; }

    public bool? Met => Target is { } target ? Saved >= target : null;
}

public class NetWorthRowDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Accounts { get; set; }
    public decimal Cards { get; set; }
    public decimal Loans { get; set; }
    public decimal Total => Accounts - Cards - Loans;
}

public class ExchangeDifferenceDto
{
    public DateOnly Date { get; set; }
    public string CardName { get; set; } = string.Empty;
    public Currency Currency { get; set; }
    public decimal Amount { get; set; }
    public decimal PurchaseRate { get; set; }
    public decimal PaymentRate { get; set; }

    /// <summary>Positive when paying cost more than what the purchases were worth.</summary>
    public decimal Difference { get; set; }
}
