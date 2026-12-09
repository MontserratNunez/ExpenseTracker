using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>A real income: money that arrived in an account. What is merely expected is an occurrence of an <see cref="IncomeSource"/>.</summary>
public class Income : UserOwnedEntity
{
    public string Description { get; set; } = string.Empty;

    /// <summary>In the currency of the account it entered.</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; }

    // The picture of the calculation when it arrived. Amount is the net received.
    public decimal GrossAmount { get; set; }
    public decimal SfsAmount { get; set; }
    public decimal AfpAmount { get; set; }
    public decimal IsrAmount { get; set; }
    public decimal OtherDeductions { get; set; }
    public IncomeDeductionMode DeductionMode { get; set; } = IncomeDeductionMode.NetEntered;

    public decimal AmountInBase { get; set; }
    public decimal ExchangeRateUsed { get; set; } = 1m;
    public DateOnly Date { get; set; }

    /// <summary>Where it entered.</summary>
    public int AccountId { get; set; }

    /// <summary>Set when it confirms an occurrence of a recurring source.</summary>
    public int? IncomeSourceId { get; set; }

    /// <summary>The date the occurrence was expected, whatever date it arrived.</summary>
    public DateOnly? OccurrenceDate { get; set; }

    /// <summary>Checked against the statement of the bank.</summary>
    public bool IsReconciled { get; set; }

    /// <summary>False for reinvested interest: it is not money to spend, so the plan does not count it.</summary>
    public bool IncludeInBudget { get; set; } = true;

    public IncomeKind IncomeKind { get; set; } = IncomeKind.OneTime;
}
