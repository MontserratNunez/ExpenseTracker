using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

/// <summary>
/// A credit card. Only an alias and the issuer are kept: never the number, the CVV or the expiry.
/// What it owes is not stored: it is the opening debt plus its purchases, minus its payments.
/// </summary>
public class CreditCard : UserOwnedEntity
{
    /// <summary>The alias: "Visa Banco X".</summary>
    public string Name { get; set; } = string.Empty;

    public string? Issuer { get; set; }

    /// <summary>The day of the month the cycle closes (1-28).</summary>
    public int StatementDay { get; set; }

    /// <summary>The day of the month the payment is due (1-28).</summary>
    public int DueDay { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Converted from a debt: the statement and due days are placeholders until the user edits the card.</summary>
    public bool NeedsReview { get; set; }

    public List<CreditCardBalance> Balances { get; set; } = new();
}
