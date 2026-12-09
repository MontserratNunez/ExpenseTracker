using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Reports;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Closing a month keeps its picture. Changing it afterwards is allowed (with a warning): the picture is
/// recalculated and marked as reopened.
/// </summary>
public class MonthCloseService
{
    private readonly IRepository<MonthClose> _closes;
    private readonly IRepository<AccountMonthBalance> _snapshots;
    private readonly MonthlyLedgerService _ledger;
    private readonly IncomeService _income;
    private readonly BudgetService _budget;
    private readonly IBudgetPlanRepository _plans;
    private readonly NetWorthService _netWorth;
    private readonly AccountBalanceService _balances;
    private readonly CreditCardService _cards;
    private readonly IDateProvider _dateProvider;
    private readonly CertificateInterestService? _certificates;

    public MonthCloseService(
        IRepository<MonthClose> closes,
        IRepository<AccountMonthBalance> snapshots,
        MonthlyLedgerService ledger,
        IncomeService income,
        BudgetService budget,
        IBudgetPlanRepository plans,
        NetWorthService netWorth,
        AccountBalanceService balances,
        CreditCardService cards,
        IDateProvider dateProvider,
        CertificateInterestService? certificates = null)
    {
        _closes = closes;
        _snapshots = snapshots;
        _ledger = ledger;
        _income = income;
        _budget = budget;
        _plans = plans;
        _netWorth = netWorth;
        _balances = balances;
        _cards = cards;
        _dateProvider = dateProvider;
        _certificates = certificates;
    }

    /// <summary>The previous month, when it has something in it and is not closed yet.</summary>
    public async Task<CloseProposalDto?> GetProposalAsync()
    {
        var month = _dateProvider.Today.AddMonths(-1);
        if (await FindAsync(month.Year, month.Month) is not null)
            return null;

        var used = (await _ledger.GetMonthAsync(month.Year, month.Month)).Any(i => i.Status == LedgerStatus.Spent);
        var received = (await _income.ListAsync(month.Year, month.Month)).Count > 0;
        var pending = await CountPendingAsync(month.Year, month.Month);
        return used || received || pending > 0
            ? new CloseProposalDto { Year = month.Year, Month = month.Month, PendingCount = pending }
            : null;
    }

    public async Task CloseAsync(int year, int month)
    {
        var today = _dateProvider.Today;
        if (new DateOnly(year, month, 1) >= new DateOnly(today.Year, today.Month, 1))
            throw new InvalidOperationException("Solo se puede cerrar un mes que ya terminó.");
        if (await FindAsync(year, month) is not null)
            throw new InvalidOperationException("Ese mes ya está cerrado.");

        if (_certificates is not null)
            await _certificates.ProcessDueAsync();

        var pending = await CountPendingAsync(year, month);
        if (pending > 0)
            throw new InvalidOperationException($"Antes de cerrar, confirma u omite lo pendiente del mes ({pending}).");

        var close = new MonthClose { Year = year, Month = month, ClosedAtUtc = DateTime.UtcNow };
        await FillAsync(close);
        await _closes.AddAsync(close);
        await SaveBalancesAsync(year, month);
    }

    /// <summary>Newest first. Each picture is brought up to date with what the month has now.</summary>
    public async Task<List<MonthCloseDto>> ListAsync()
    {
        var closes = (await _closes.ListAsync()).OrderByDescending(c => c.Year).ThenByDescending(c => c.Month).ToList();
        foreach (var close in closes)
        {
            var before = (close.GrossIncome, close.Deductions, close.Income, close.Used, close.Saved, close.SavingsTarget, close.BudgetPlanId, close.NetWorth);
            await FillAsync(close);
            if (before != (close.GrossIncome, close.Deductions, close.Income, close.Used, close.Saved, close.SavingsTarget, close.BudgetPlanId, close.NetWorth))
                await _closes.UpdateAsync(close);
            await SaveBalancesAsync(close.Year, close.Month);
        }

        return closes.Select(c => new MonthCloseDto
        {
            Year = c.Year,
            Month = c.Month,
            Income = c.Income,
            Used = c.Used,
            Saved = c.Saved,
            SavingsTarget = c.SavingsTarget,
            NetWorth = c.NetWorth,
            IsReopened = c.IsReopened
        }).ToList();
    }

    /// <summary>The closed months those dates fall in, as the first day of each.</summary>
    public async Task<List<DateOnly>> GetClosedAsync(params DateOnly[] dates)
    {
        var closed = (await _closes.ListAsync()).Select(c => new DateOnly(c.Year, c.Month, 1)).ToHashSet();
        return dates.Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().Where(closed.Contains).Order().ToList();
    }

    /// <summary>Marks those closed months as changed after closing.</summary>
    public async Task ReopenAsync(IEnumerable<DateOnly> months)
    {
        foreach (var month in months)
        {
            if (await FindAsync(month.Year, month.Month) is { IsReopened: false } close)
            {
                close.IsReopened = true;
                await _closes.UpdateAsync(close);
            }
        }
    }

    private async Task<MonthClose?> FindAsync(int year, int month)
        => (await _closes.ListAsync(c => c.Year == year && c.Month == month)).FirstOrDefault();

    private async Task<int> CountPendingAsync(int year, int month)
        => (await _ledger.GetMonthAsync(year, month)).Count(i => i.State == OccurrenceState.ToConfirm)
           + (await _income.GetExpectedAsync(year, month)).Count(e => e.State == OccurrenceState.ToConfirm);

    private async Task FillAsync(MonthClose close)
    {
        var plan = (await _plans.GetAllWithAllocationsAsync()).FirstOrDefault(p => p.AppliesTo(close.Year, close.Month));
        var status = await _budget.GetPlanStatusAsync(close.Year, close.Month);

        close.Income = (await _income.GetMonthlyIncomeAsync(close.Year, close.Month)).Total;
        var withheld = (await _income.GetDeductionsByMonthAsync(close.Year))[close.Month - 1];
        close.GrossIncome = withheld.Gross;
        close.Deductions = withheld.Total;
        close.Used = (await _ledger.GetMonthAsync(close.Year, close.Month)).Where(i => i.Status == LedgerStatus.Spent).Sum(i => i.AmountInBase);
        close.Saved = close.Income - close.Used;
        close.SavingsTarget = status.Savings?.Reserve ?? 0m;
        close.BudgetPlanId = plan?.Id;
        close.NetWorth = Math.Round((await _netWorth.GetOnAsync(new[] { EndOf(close.Year, close.Month) }))[0].Total, 2);
    }

    private async Task SaveBalancesAsync(int year, int month)
    {
        var end = EndOf(year, month);
        var wanted = (await _balances.GetBalancesAsync(end))
            .Select(b => (AccountId: (int?)b.Key, CardId: (int?)null, Balance: b.Value))
            .Concat((await _cards.GetDebtsOnAsync(end)).Select(d => (AccountId: (int?)null, CardId: (int?)d.Key, Balance: d.Value)))
            .ToList();
        var saved = await _snapshots.ListAsync(s => s.Year == year && s.Month == month);

        foreach (var (accountId, cardId, balance) in wanted)
        {
            var existing = saved.FirstOrDefault(s => s.AccountId == accountId && s.CreditCardBalanceId == cardId);
            if (existing is null)
            {
                await _snapshots.AddAsync(new AccountMonthBalance
                {
                    Year = year, Month = month, AccountId = accountId, CreditCardBalanceId = cardId, Balance = balance
                });
            }
            else if (existing.Balance != balance)
            {
                existing.Balance = balance;
                await _snapshots.UpdateAsync(existing);
            }
        }
    }

    private static DateOnly EndOf(int year, int month) => new(year, month, DateTime.DaysInMonth(year, month));
}
