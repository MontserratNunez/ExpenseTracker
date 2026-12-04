using ExpenseTracker.Core.Domain.Common;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Entities;

public class DebtPayment : UserOwnedEntity
{
    public int DebtId { get; set; }
    public Debt? Debt { get; set; }
    public DebtPaymentKind Kind { get; set; } = DebtPaymentKind.Installment;

    /// <summary>The account the money left. Only payments from before accounts existed have none.</summary>
    public int? FromAccountId { get; set; }

    /// <summary>Everything that left the account: interest + principal + other charges.</summary>
    public decimal Amount { get; set; }

    public DateOnly Date { get; set; }
    public decimal InterestPortion { get; set; }
    public decimal PrincipalPortion { get; set; }

    /// <summary>Insurance, late fees or commissions included in the installment: a cost, like the interest.</summary>
    public decimal OtherCharges { get; set; }

    public string? Notes { get; set; }

    /// <summary>Checked against the statement of the bank.</summary>
    public bool IsReconciled { get; set; }
}
