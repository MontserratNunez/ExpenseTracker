using ExpenseTracker.Core.Application.DTOs.Goals;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

public class GoalService
{
    private readonly IRepository<Goal> _goals;
    private readonly IRepository<GoalAccount> _links;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Income> _incomes;
    private readonly IExpenseRepository _expenses;
    private readonly IDebtRepository _debts;
    private readonly MonthlyLedgerService _ledger;
    private readonly IncomeService _income;
    private readonly AccountBalanceService _balances;
    private readonly BudgetService _budget;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public GoalService(
        IRepository<Goal> goals,
        IRepository<GoalAccount> links,
        IRepository<Account> accounts,
        IRepository<Income> incomes,
        IExpenseRepository expenses,
        IDebtRepository debts,
        MonthlyLedgerService ledger,
        IncomeService income,
        AccountBalanceService balances,
        BudgetService budget,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _goals = goals;
        _links = links;
        _accounts = accounts;
        _incomes = incomes;
        _expenses = expenses;
        _debts = debts;
        _ledger = ledger;
        _income = income;
        _balances = balances;
        _budget = budget;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    // ---------- CRUD ----------

    public async Task<GoalDto?> GetByIdAsync(int id)
    {
        var goal = await _goals.GetByIdAsync(id);
        if (goal is null)
            return null;

        var accountIds = (await _links.ListAsync(l => l.GoalId == id)).Select(l => l.AccountId).ToList();
        return ToDto(goal, accountIds, await _accounts.ListAsync());
    }

    public async Task<GoalDto> CreateAsync(GoalInput input)
    {
        var accountIds = await ValidateAsync(input, new List<int>());

        var goal = new Goal { IsActive = true };
        Apply(goal, input);
        await _goals.AddAsync(goal);
        await SaveLinksAsync(goal.Id, accountIds);
        return ToDto(goal, accountIds, await _accounts.ListAsync());
    }

    public async Task<GoalDto> UpdateAsync(int id, GoalInput input)
    {
        var goal = await _goals.GetByIdAsync(id) ?? throw new InvalidOperationException("La meta no existe.");
        var linked = (await _links.ListAsync(l => l.GoalId == id)).Select(l => l.AccountId).ToList();
        var accountIds = await ValidateAsync(input, linked);

        Apply(goal, input);
        await _goals.UpdateAsync(goal);
        await SaveLinksAsync(id, accountIds);
        return ToDto(goal, accountIds, await _accounts.ListAsync());
    }

    public async Task DeleteAsync(int id)
    {
        var goal = await _goals.GetByIdAsync(id) ?? throw new InvalidOperationException("La meta no existe.");
        await SaveLinksAsync(id, new List<int>());
        await _goals.DeleteAsync(goal);
    }

    // ---------- Status (rule 5.6) ----------

    public async Task<List<GoalStatusDto>> GetGoalsStatusAsync()
    {
        var goals = await _goals.ListAsync(g => g.IsActive);
        if (goals.Count == 0)
            return new List<GoalStatusDto>();

        var today = _dateProvider.Today;
        var periods = goals.ToDictionary(g => g.Id, g => GetEffectivePeriod(g, today));
        var accounts = await _accounts.ListAsync();
        var links = (await _links.ListAsync()).ToLookup(l => l.GoalId, l => l.AccountId);

        var byBalance = await GetBalanceProgressAsync(
            goals.Where(g => g.TrackingMode == GoalTrackingMode.AccountBalance).ToList(), periods, links, accounts, today);
        var savedByMonth = await GetSavingsByMonthAsync(
            goals.Where(g => g.TrackingMode == GoalTrackingMode.MonthlySavings).Select(g => periods[g.Id]).ToList(), today);

        // The reserve that can still be changed is the one of next month.
        var nextMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        var reserve = (await _budget.GetPlanStatusAsync(nextMonth.Year, nextMonth.Month)).Savings?.Reserve;

        var result = new List<GoalStatusDto>();
        foreach (var goal in goals)
        {
            var (start, end) = periods[goal.Id];
            var firstMonth = new DateOnly(start.Year, start.Month, 1);
            var progress = goal.TrackingMode == GoalTrackingMode.AccountBalance
                ? byBalance[goal.Id]
                : savedByMonth.Where(m => m.Key >= firstMonth && m.Key <= end).Sum(m => m.Value);

            var dto = Evaluate(goal, start, end, today, progress);
            dto.Goal = ToDto(goal, links[goal.Id].ToList(), accounts);
            // For monthly goals the dates shown are the current month, not the stored ones.
            dto.Goal.StartDate = start;
            dto.Goal.EndDate = end;
            ComparePlan(dto, reserve, nextMonth);
            result.Add(dto);
        }

        return result
            .OrderBy(s => s.State is GoalState.Completed or GoalState.Missed)
            .ThenBy(s => s.Goal.EndDate)
            .ThenBy(s => s.Goal.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ---------- Progress ----------

    /// <summary>
    /// How much the linked accounts grew: their balance today (or at the end of the period) minus the one the
    /// day before it started. The growth is what gets converted, so a change of rate alone is not savings.
    /// </summary>
    private async Task<Dictionary<int, decimal>> GetBalanceProgressAsync(
        List<Goal> goals, Dictionary<int, (DateOnly Start, DateOnly End)> periods,
        ILookup<int, int> links, List<Account> accounts, DateOnly today)
    {
        var result = goals.ToDictionary(g => g.Id, _ => 0m);
        var started = goals.Where(g => periods[g.Id].Start <= today).ToList();
        if (started.Count == 0)
            return result;

        DateOnly Last(Goal g) => periods[g.Id].End < today ? periods[g.Id].End : today;
        DateOnly Baseline(Goal g) => periods[g.Id].Start.AddDays(-1);

        var balances = await _balances.GetBalancesByDateAsync(started.SelectMany(g => new[] { Baseline(g), Last(g) }));
        var currencies = accounts.ToDictionary(a => a.Id, a => a.Currency);
        var converter = await _currency.GetConverterAsync(currencies.Values);

        foreach (var goal in started)
        {
            var last = Last(goal);
            result[goal.Id] = links[goal.Id]
                .Where(currencies.ContainsKey)
                .Sum(id => converter.ToBase(balances[last][id] - balances[Baseline(goal)][id], currencies[id], last));
        }

        return result;
    }

    /// <summary>
    /// What was saved in each month of the periods up to the current one, keyed by its first day. A past month
    /// counts only what really happened; the current one also what is still expected, as the Plan page does.
    /// A month with a deficit is negative.
    /// </summary>
    private async Task<Dictionary<DateOnly, decimal>> GetSavingsByMonthAsync(List<(DateOnly Start, DateOnly End)> periods, DateOnly today)
    {
        var result = new Dictionary<DateOnly, decimal>();
        if (periods.Count == 0)
            return result;

        var current = new DateOnly(today.Year, today.Month, 1);
        var earliest = periods.Min(p => p.Start);
        var first = new DateOnly(earliest.Year, earliest.Month, 1);

        if (first < current)
        {
            var to = current.AddDays(-1);
            var incomes = await _incomes.ListAsync(i => i.Date >= first && i.Date <= to);
            var expenses = await _expenses.GetByRangeAsync(first, to);
            var debts = await _debts.GetAllWithPaymentsAsync();
            var converter = await _currency.GetConverterAsync(debts.Select(d => d.Currency));

            for (var month = first; month < current; month = month.AddMonths(1))
            {
                bool In(DateOnly date) => date.Year == month.Year && date.Month == month.Month;

                result[month] = incomes.Where(i => In(i.Date)).Sum(i => i.AmountInBase)
                    - expenses.Where(e => In(e.Date)).Sum(e => e.SignedAmountInBase)
                    - debts.Sum(d => d.Payments.Where(p => In(p.Date)).Sum(p => converter.ToBase(p.Amount, d.Currency, p.Date)));
            }
        }

        if (periods.Any(p => p.Start <= today && p.End >= current))
        {
            var income = (await _income.GetMonthlyIncomeAsync(today.Year, today.Month)).Total;
            var committed = (await _ledger.GetMonthAsync(today.Year, today.Month)).Sum(i => i.AmountInBase);
            result[current] = income - committed;
        }

        return result;
    }

    private static void ComparePlan(GoalStatusDto dto, decimal? reserve, DateOnly nextMonth)
    {
        dto.PlannedMonthly = reserve;
        if (reserve is null || dto.State is not (GoalState.OnTrack or GoalState.Behind))
            return;

        // A monthly goal repeats: it needs its whole target every month, not what is left of this one.
        var monthly = dto.Goal.Period == GoalPeriod.Monthly;
        if (!monthly && dto.Goal.EndDate < nextMonth)
            return;

        dto.SuggestedReserve = monthly ? dto.Goal.TargetAmount : dto.RequiredMonthly;
        dto.PlanBelowRequired = dto.SuggestedReserve > reserve.Value;
    }

    // ---------- Calculation ----------

    /// <summary>A monthly goal restarts every month; the others use their stored dates.</summary>
    private static (DateOnly Start, DateOnly End) GetEffectivePeriod(Goal goal, DateOnly today)
    {
        if (goal.Period == GoalPeriod.Monthly)
            return (new DateOnly(today.Year, today.Month, 1), new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)));

        return (goal.StartDate, goal.EndDate);
    }

    private static GoalStatusDto Evaluate(Goal goal, DateOnly start, DateOnly end, DateOnly today, decimal progress)
    {
        var target = goal.TargetAmount;
        var remaining = Math.Max(0m, target - progress);

        var dto = new GoalStatusDto
        {
            Progress = progress,
            ProgressPercent = target > 0 ? Math.Round(progress / target * 100m, 1) : 0m,
            Remaining = remaining,
            Projection = progress
        };

        if (progress >= target)
        {
            dto.State = GoalState.Completed;
            dto.RemainingMonths = Math.Max(1, CompleteMonths(today > start ? today : start, end));
            return dto;
        }

        if (start > today)
        {
            dto.State = GoalState.NotStarted;
            dto.RemainingMonths = Math.Max(1, CompleteMonths(start, end));
            dto.RequiredMonthly = Round(remaining / dto.RemainingMonths);
            return dto;
        }

        if (end < today)
        {
            dto.State = GoalState.Missed;
            dto.Shortfall = remaining;
            return dto;
        }

        if (goal.Period == GoalPeriod.Monthly)
        {
            // Within a month there are no "remaining months": project the current pace to month end.
            dto.RemainingMonths = 1;
            dto.RequiredMonthly = remaining;
            dto.AverageMonthly = progress;
            dto.Projection = Round(progress / today.Day * DateTime.DaysInMonth(today.Year, today.Month));
        }
        else
        {
            var totalMonths = MonthSpan(start, end);
            var elapsed = Math.Clamp(MonthSpan(start, today), 1, totalMonths);

            dto.RemainingMonths = Math.Max(1, CompleteMonths(today, end));
            dto.RequiredMonthly = Round(remaining / dto.RemainingMonths);
            dto.AverageMonthly = Round(progress / elapsed);
            dto.Projection = Round(progress + dto.AverageMonthly * dto.RemainingMonths);
        }

        dto.State = dto.Projection >= target ? GoalState.OnTrack : GoalState.Behind;
        dto.Shortfall = Math.Max(0m, target - dto.Projection);
        return dto;
    }

    /// <summary>Whole months between two dates (a month only counts once its day has been reached).</summary>
    private static int CompleteMonths(DateOnly from, DateOnly to)
    {
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
        if (to.Day < from.Day)
            months--;
        return Math.Max(0, months);
    }

    /// <summary>Calendar months touched from one date to another, both included.</summary>
    private static int MonthSpan(DateOnly from, DateOnly to)
        => (to.Year - from.Year) * 12 + to.Month - from.Month + 1;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    // ---------- Helpers ----------

    /// <summary>Returns the accounts to link. One already linked may stay even if it stopped being for savings.</summary>
    private async Task<List<int>> ValidateAsync(GoalInput input, List<int> alreadyLinked)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException("El nombre es obligatorio.");
        if (input.TargetAmount <= 0)
            throw new ArgumentException("El objetivo debe ser mayor que cero.");
        if (!Enum.IsDefined(input.Period))
            throw new ArgumentException("El periodo no es válido.");
        if (!Enum.IsDefined(input.TrackingMode))
            throw new ArgumentException("La forma de medir la meta no es válida.");

        switch (input.Period)
        {
            case GoalPeriod.Annual when input.Year < 2000 || input.Year > 2200:
                throw new ArgumentException("El año no es válido.");
            case GoalPeriod.Custom when input.EndDate < input.StartDate:
                throw new ArgumentException("La fecha de fin no puede ser anterior a la de inicio.");
        }

        if (input.TrackingMode != GoalTrackingMode.AccountBalance)
            return new List<int>();

        var ids = input.AccountIds.Distinct().ToList();
        if (ids.Count == 0)
            throw new ArgumentException("Seleccione al menos una cuenta de ahorro.");

        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id);
        foreach (var id in ids)
        {
            if (!accounts.TryGetValue(id, out var account))
                throw new InvalidOperationException("La cuenta vinculada no existe.");
            if (account.Purpose != AccountPurpose.Savings && !alreadyLinked.Contains(id))
                throw new InvalidOperationException($"«{account.Name}» no es una cuenta de ahorro.");
        }

        return ids;
    }

    private async Task SaveLinksAsync(int goalId, List<int> accountIds)
    {
        var existing = await _links.ListAsync(l => l.GoalId == goalId);
        foreach (var link in existing.Where(l => !accountIds.Contains(l.AccountId)))
            await _links.DeleteAsync(link);
        foreach (var id in accountIds.Where(id => existing.All(l => l.AccountId != id)))
            await _links.AddAsync(new GoalAccount { GoalId = goalId, AccountId = id });
    }

    private void Apply(Goal goal, GoalInput input)
    {
        goal.Name = input.Name.Trim();
        goal.TargetAmount = input.TargetAmount;
        goal.Period = input.Period;
        goal.TrackingMode = input.TrackingMode;
        goal.Icon = string.IsNullOrWhiteSpace(input.Icon) ? null : input.Icon.Trim();

        switch (input.Period)
        {
            case GoalPeriod.Annual:
                goal.StartDate = new DateOnly(input.Year, 1, 1);
                goal.EndDate = new DateOnly(input.Year, 12, 31);
                break;
            case GoalPeriod.Monthly:
                var today = _dateProvider.Today;
                goal.StartDate = new DateOnly(today.Year, today.Month, 1);
                goal.EndDate = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
                break;
            default:
                goal.StartDate = input.StartDate;
                goal.EndDate = input.EndDate;
                break;
        }
    }

    private static GoalDto ToDto(Goal goal, List<int> accountIds, List<Account> accounts) => new()
    {
        Id = goal.Id,
        Name = goal.Name,
        TargetAmount = goal.TargetAmount,
        Period = goal.Period,
        StartDate = goal.StartDate,
        EndDate = goal.EndDate,
        TrackingMode = goal.TrackingMode,
        AccountIds = accountIds,
        AccountNames = accounts.Where(a => accountIds.Contains(a.Id)).Select(a => a.Name)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(),
        Icon = goal.Icon
    };
}
