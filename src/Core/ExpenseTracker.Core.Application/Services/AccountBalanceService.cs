using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// The balance of an account: its opening balance plus what came in and went out up to a date.
/// Nothing else writes a balance; this is the only place that adds it up.
/// </summary>
public class AccountBalanceService
{
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Transfer> _transfers;
    private readonly IRepository<AccountAdjustment> _adjustments;
    private readonly IRepository<Income> _incomes;
    private readonly IRepository<Expense> _expenses;
    private readonly IRepository<CreditCardPayment> _cardPayments;
    private readonly IDebtRepository _debts;
    private readonly IDateProvider _dateProvider;

    public AccountBalanceService(
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        IRepository<Income> incomes,
        IRepository<Expense> expenses,
        IRepository<CreditCardPayment> cardPayments,
        IDebtRepository debts,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _transfers = transfers;
        _adjustments = adjustments;
        _incomes = incomes;
        _expenses = expenses;
        _cardPayments = cardPayments;
        _debts = debts;
        _dateProvider = dateProvider;
    }

    /// <summary>Balance of every account on a date (today by default), keyed by account id.</summary>
    public async Task<Dictionary<int, decimal>> GetBalancesAsync(DateOnly? date = null)
    {
        var day = date ?? _dateProvider.Today;
        return (await GetBalancesByDateAsync(new[] { day }))[day];
    }

    /// <summary>Balances on several dates, loading the movements only once.</summary>
    public async Task<Dictionary<DateOnly, Dictionary<int, decimal>>> GetBalancesByDateAsync(IEnumerable<DateOnly> dates)
    {
        var accounts = await _accounts.ListAsync();
        var transfers = await _transfers.ListAsync();
        var adjustments = await _adjustments.ListAsync();
        var incomes = await _incomes.ListAsync();
        var expenses = await _expenses.ListAsync(e => e.AccountId != null);
        var payments = await _cardPayments.ListAsync();
        var debtPayments = await _debts.GetPaymentsAsync();
        return dates.Distinct().ToDictionary(
            date => date,
            date => Calculate(accounts, transfers, adjustments, incomes, expenses, payments, debtPayments, date));
    }

    public async Task<decimal> GetBalanceAsync(int accountId, DateOnly? date = null)
    {
        var balances = await GetBalancesAsync(date);
        return balances.TryGetValue(accountId, out var balance)
            ? balance
            : throw new InvalidOperationException("La cuenta no existe.");
    }

    /// <summary>
    /// Everything that moves an account, in one place for the statement to follow. An expense paid in cash or from a bank
    /// takes money out (a refund gives it back); an income that arrived puts it in; paying a card or a debt takes out what was debited. Occurrences that are only expected move nothing.
    /// </summary>
    public static Dictionary<int, decimal> Calculate(
        IEnumerable<Account> accounts, IEnumerable<Transfer> transfers, IEnumerable<AccountAdjustment> adjustments,
        IEnumerable<Income> incomes, IEnumerable<Expense> expenses, IEnumerable<CreditCardPayment> cardPayments, IEnumerable<DebtPayment> debtPayments, DateOnly date)
    {
        var balances = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);

        foreach (var transfer in transfers.Where(t => t.Date <= date))
        {
            if (balances.ContainsKey(transfer.FromAccountId))
                balances[transfer.FromAccountId] -= transfer.AmountFrom;
            if (balances.ContainsKey(transfer.ToAccountId))
                balances[transfer.ToAccountId] += transfer.AmountTo;
        }

        foreach (var adjustment in adjustments.Where(a => a.Date <= date))
        {
            if (balances.ContainsKey(adjustment.AccountId))
                balances[adjustment.AccountId] += adjustment.Amount;
        }

        foreach (var income in incomes.Where(i => i.Date <= date))
        {
            if (balances.ContainsKey(income.AccountId))
                balances[income.AccountId] += income.Amount;
        }

        foreach (var expense in expenses.Where(e => e.Date <= date && e.AccountId is not null))
        {
            if (balances.ContainsKey(expense.AccountId!.Value))
                balances[expense.AccountId!.Value] += expense.AccountEffect;
        }

        foreach (var payment in cardPayments.Where(p => p.Date <= date))
        {
            if (balances.ContainsKey(payment.FromAccountId))
                balances[payment.FromAccountId] -= payment.AmountDebited;
        }

        foreach (var payment in debtPayments.Where(p => p.Date <= date && p.FromAccountId is not null))
        {
            if (balances.ContainsKey(payment.FromAccountId!.Value))
                balances[payment.FromAccountId!.Value] -= payment.Amount;
        }

        return balances;
    }
}
