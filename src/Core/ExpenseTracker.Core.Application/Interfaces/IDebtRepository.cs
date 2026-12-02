using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Interfaces;

public interface IDebtRepository : IRepository<Debt>
{
    Task<Debt?> GetWithPaymentsAsync(int id);
    Task<List<Debt>> GetOpenWithPaymentsAsync();

    /// <summary>All debts (open and closed) with their payments.</summary>
    Task<List<Debt>> GetAllWithPaymentsAsync();
    Task AddPaymentAsync(DebtPayment payment);
    Task DeletePaymentAsync(int paymentId);
    Task UpdatePaymentAsync(DebtPayment payment);

    /// <summary>Every payment of every debt of the user.</summary>
    Task<List<DebtPayment>> GetPaymentsAsync();
}
