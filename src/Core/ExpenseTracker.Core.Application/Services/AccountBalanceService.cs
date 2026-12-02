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
    private readonly IDateProvider _dateProvider;

    public AccountBalanceService(
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<AccountAdjustment> adjustments,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _transfers = transfers;
        _adjustments = adjustments;
        _dateProvider = dateProvider;
    }

    /// <summary>Balance of every account on a date (today by default), keyed by account id.</summary>
    public async Task<Dictionary<int, decimal>> GetBalancesAsync(DateOnly? date = null)
    {
        var accounts = await _accounts.ListAsync();
        var transfers = await _transfers.ListAsync();
        var adjustments = await _adjustments.ListAsync();
        return Calculate(accounts, transfers, adjustments, date ?? _dateProvider.Today);
    }

    public async Task<decimal> GetBalanceAsync(int accountId, DateOnly? date = null)
    {
        var balances = await GetBalancesAsync(date);
        return balances.TryGetValue(accountId, out var balance)
            ? balance
            : throw new InvalidOperationException("La cuenta no existe.");
    }

    /// <summary>Everything that moves an account, in one place for the statement to follow.</summary>
    public static Dictionary<int, decimal> Calculate(
        IEnumerable<Account> accounts, IEnumerable<Transfer> transfers, IEnumerable<AccountAdjustment> adjustments, DateOnly date)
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

        return balances;
    }
}
