namespace ExpenseTracker.Core.Application.DTOs.Reports;

public enum ReconciliationKind
{
    Income = 1,
    Expense = 2,
    TransferOut = 3,
    TransferIn = 4,
    Adjustment = 5,
    CardPayment = 6,
    DebtPayment = 7
}

public class ReconciliationMovementDto
{
    public ReconciliationKind Kind { get; set; }
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Signed, in the currency of the account.</summary>
    public decimal Amount { get; set; }

    public bool IsReconciled { get; set; }
}

public class AccountReconciliationDto
{
    public decimal Calculated { get; set; }
    public List<ReconciliationMovementDto> Movements { get; set; } = new();
}

public class CardCheckDto
{
    public decimal Calculated { get; set; }

    /// <summary>Statement minus calculated.</summary>
    public decimal Difference { get; set; }

    public string Suggestion { get; set; } = string.Empty;
}

public class MonthCloseDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Income { get; set; }
    public decimal Used { get; set; }
    public decimal Saved { get; set; }
    public decimal SavingsTarget { get; set; }
    public decimal NetWorth { get; set; }
    public bool IsReopened { get; set; }
}

public class CloseProposalDto
{
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>Expected expenses and incomes of the month still to confirm or skip.</summary>
    public int PendingCount { get; set; }
}
