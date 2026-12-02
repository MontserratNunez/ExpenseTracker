namespace ExpenseTracker.Core.Domain.Enums;

/// <summary>Debts are loans and mortgages. Credit cards have their own module; a car or personal loan is a Loan named as such.</summary>
public enum DebtType
{
    Loan = 1,
    Mortgage = 2
}

/// <summary>What a payment of a debt is: the usual installment or an extra payment that only lowers the principal.</summary>
public enum DebtPaymentKind
{
    Installment = 1,
    ExtraPrincipal = 2
}
