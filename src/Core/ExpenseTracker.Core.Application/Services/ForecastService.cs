using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Forecast;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Estimated consumption: Recurring + Debts + Variables + card interest, with projected income. A card purchase
/// counts in the month it is made; paying the card is not consumption (see <see cref="CashFlowService"/>).
/// </summary>
public class ForecastService
{
    private const int HistoryMonths = 3;

    private readonly IExpenseRepository _expenses;
    private readonly IRecurringExpenseRepository _templates;
    private readonly IDebtRepository _debts;
    private readonly IRepository<Category> _categories;
    private readonly CurrencyService _currency;
    private readonly BudgetService _budget;
    private readonly IncomeService _income;
    private readonly CardProjectionService _cards;
    private readonly MonthlyLedgerService _ledger;
    private readonly IDateProvider _dateProvider;

    public ForecastService(
        IExpenseRepository expenses,
        IRecurringExpenseRepository templates,
        IDebtRepository debts,
        IRepository<Category> categories,
        CurrencyService currency,
        BudgetService budget,
        IncomeService income,
        CardProjectionService cards,
        MonthlyLedgerService ledger,
        IDateProvider dateProvider)
    {
        _expenses = expenses;
        _templates = templates;
        _debts = debts;
        _categories = categories;
        _currency = currency;
        _budget = budget;
        _income = income;
        _cards = cards;
        _ledger = ledger;
        _dateProvider = dateProvider;
    }

    // ---------- Shortcuts ----------

    /// <summary>The whole next calendar month.</summary>
    public Task<ForecastDto> GetNextMonthAsync()
    {
        var next = FirstOfMonth(_dateProvider.Today).AddMonths(1);
        return EstimateAsync(next, next.AddMonths(1).AddDays(-1));
    }

    /// <summary>From tomorrow to 31 December. Of the current month only what is still pending counts.</summary>
    public Task<ForecastDto> GetRestOfYearAsync()
    {
        var today = _dateProvider.Today;
        return EstimateAsync(today.AddDays(1), new DateOnly(today.Year, 12, 31));
    }

    /// <summary>1 January to 31 December of next year.</summary>
    public Task<ForecastDto> GetNextYearAsync()
    {
        var year = _dateProvider.Today.Year + 1;
        return EstimateAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
    }

    // ---------- Estimate ----------

    public async Task<ForecastDto> EstimateAsync(DateOnly from, DateOnly to)
    {
        var result = new ForecastDto { From = from, To = to };
        if (to < from)
            return result; // e.g. "rest of the year" on 31 December

        var today = _dateProvider.Today;
        var thisMonth = FirstOfMonth(today);

        // A range that starts later in the current month also counts the installments of that
        // month that are still unpaid, even when their due date has already passed.
        var includeUnpaidThisMonth = from > today && FirstOfMonth(from) == thisMonth;

        var recurring = await _templates.GetActiveAsync(from, to);
        var debts = await _debts.GetAllWithPaymentsAsync();
        var categories = (await _categories.ListAsync()).ToDictionary(c => c.Id);
        var converter = recurring.Count > 0 || debts.Count > 0 ? await _currency.GetConverterAsync() : null;

        var spending = await GetSpendingAsync(to);
        var statements = await _cards.ProjectAsync(spending.Cards, spending.CardPurchases, to);
        var historyRates = spending.History;
        var planned = new Dictionary<int, decimal>();
        var byCategory = new Dictionary<int, decimal>();
        var assignedByMonth = await _budget.GetAssignedByMonthAsync(from, to);
        var incomeByMonth = await _income.GetProjectedIncomeByMonthAsync(from, to);

        // Installments are simulated once per debt; each month then picks its own rows.
        var schedules = debts
            .Select(d => (Debt: d, Rows: AmortizationCalculator.ForDebt(d, today).Rows))
            .Where(s => s.Rows.Count > 0)
            .ToList();

        var recurringItems = new Dictionary<int, ForecastItemDto>();
        var debtItems = new Dictionary<int, ForecastItemDto>();
        var variableTotals = new Dictionary<int, decimal>();
        var variableBasis = new Dictionary<int, VariableBasis>();

        for (var monthStart = FirstOfMonth(from); monthStart <= to; monthStart = monthStart.AddMonths(1))
        {
            var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
            var monthEnd = new DateOnly(monthStart.Year, monthStart.Month, daysInMonth);
            var windowStart = from > monthStart ? from : monthStart;
            var windowEnd = to < monthEnd ? to : monthEnd;

            var month = new ForecastMonthDto
            {
                Year = monthStart.Year,
                Month = monthStart.Month,
                IsPartial = windowStart != monthStart || windowEnd != monthEnd
            };

            // Recurring expenses: every occurrence inside the window.
            foreach (var expense in recurring)
            {
                var dates = RecurrenceCalculator.GetOccurrences(
                    expense.StartDate, expense.Frequency, expense.EndDate, windowStart, windowEnd);
                var count = dates.Count;
                if (count == 0)
                    continue;

                var amount = dates.Sum(date => converter!.ToBase(expense.Amount, expense.Currency, date));
                month.Recurring += amount;
                byCategory[expense.CategoryId] = byCategory.GetValueOrDefault(expense.CategoryId) + amount;
                AddItem(recurringItems, expense.Id, expense.Name, CategoryName(categories, expense.CategoryId), count, amount);
            }

            // Debts: simulated installments, only until each debt is paid off.
            foreach (var (debt, rows) in schedules)
            {
                foreach (var row in rows)
                {
                    var inWindow = row.Date >= windowStart && row.Date <= windowEnd;
                    var unpaidThisMonth = includeUnpaidThisMonth && monthStart == thisMonth
                                          && FirstOfMonth(row.Date) == thisMonth && row.Date < windowStart;
                    if (!inWindow && !unpaidThisMonth)
                        continue;

                    var amount = converter!.ToBase(row.Payment, debt.Currency, row.Date);
                    month.Debts += amount;
                    AddItem(debtItems, debt.Id, debt.Name, MonthlyLedgerService.DebtsCategoryName, 1, amount);
                }
            }

            // Variables: monthly estimate scaled by the share of the month the window covers.
            var share = (decimal)(windowEnd.DayNumber - windowStart.DayNumber + 1) / daysInMonth;
            // Without history, the plan in force that month is used (a month without plan adds nothing).
            foreach (var (categoryId, rate) in AddPlanRates(historyRates, assignedByMonth[monthStart], recurring, converter, monthStart))
            {
                variableBasis[categoryId] = rate.Basis;
                var amount = rate.Monthly * share;
                month.Variables += amount;
                variableTotals[categoryId] = variableTotals.GetValueOrDefault(categoryId) + amount;
                byCategory[categoryId] = byCategory.GetValueOrDefault(categoryId) + amount;
            }

            foreach (var (categoryId, assigned) in assignedByMonth[monthStart])
                planned[categoryId] = planned.GetValueOrDefault(categoryId) + assigned * share;

            month.FinancialCosts = Round(statements
                .Where(x => x.InterestDate >= windowStart && x.InterestDate <= windowEnd)
                .Sum(x => x.Interest));

            month.Recurring = Round(month.Recurring);
            month.Debts = Round(month.Debts);
            month.Variables = Round(month.Variables);
            month.TotalExpenses = month.Recurring + month.Debts + month.Variables + month.FinancialCosts;
            month.Income = Round(incomeByMonth.GetValueOrDefault(monthStart));
            month.Balance = month.Income - month.TotalExpenses;
            result.Months.Add(month);
        }

        result.RecurringItems = recurringItems.Values.OrderByDescending(i => i.Amount).ToList();
        result.DebtItems = debtItems.Values.OrderByDescending(i => i.Amount).ToList();
        result.VariableItems = variableTotals
            .Where(v => Round(v.Value) > 0)
            .Select(v => new ForecastVariableDto
            {
                CategoryId = v.Key,
                CategoryName = CategoryName(categories, v.Key),
                CategoryColor = categories.TryGetValue(v.Key, out var c) ? c.Color : "#6C757D",
                Amount = Round(v.Value),
                Basis = variableBasis[v.Key]
            })
            .OrderByDescending(v => v.Amount)
            .ToList();

        result.CategoryItems = byCategory.Keys.Union(planned.Keys)
            .Select(id => new ForecastCategoryDto
            {
                CategoryName = CategoryName(categories, id),
                CategoryColor = categories.TryGetValue(id, out var c) ? c.Color : "#6C757D",
                Amount = Round(byCategory.GetValueOrDefault(id)),
                PlanAmount = planned.TryGetValue(id, out var assigned) ? Round(assigned) : null
            })
            .Where(c => c.Amount > 0 || c.PlanAmount > 0)
            .OrderByDescending(c => c.Amount)
            .ToList();

        result.FinancialCostsTotal = result.Months.Sum(m => m.FinancialCosts);
        result.RecurringTotal = result.Months.Sum(m => m.Recurring);
        result.DebtsTotal = result.Months.Sum(m => m.Debts);
        result.VariablesTotal = result.Months.Sum(m => m.Variables);
        result.TotalExpenses = result.RecurringTotal + result.DebtsTotal + result.VariablesTotal + result.FinancialCostsTotal;
        result.ProjectedIncome = result.Months.Sum(m => m.Income);
        result.Balance = result.ProjectedIncome - result.TotalExpenses;
        return result;
    }

    // ---------- Where it is paid from ----------

    /// <summary>
    /// The expected spending from tomorrow to <paramref name="to"/>, split into what leaves the accounts (by month)
    /// and what is charged to the cards. In the current month it includes what is expected and not confirmed yet.
    /// </summary>
    public async Task<EstimatedSpending> GetSpendingAsync(DateOnly to)
    {
        var today = _dateProvider.Today;
        var thisMonth = FirstOfMonth(today);
        var recurring = await _templates.GetActiveAsync(thisMonth, to);
        var converter = recurring.Count > 0 ? await _currency.GetConverterAsync() : null;
        var assignedByMonth = await _budget.GetAssignedByMonthAsync(thisMonth, to);

        var spending = new EstimatedSpending { Cards = await _cards.GetActiveCardsAsync() };
        var balances = spending.Cards.SelectMany(c => c.Balances).ToList();
        var origins = await LoadHistoryAsync(thisMonth, spending);

        void Add(DateOnly date, int? balanceId, decimal amount)
        {
            var month = FirstOfMonth(date);
            if (balanceId is { } id && balances.Any(b => b.Id == id))
                spending.CardPurchases.Add(new CardPurchase { BalanceId = id, Date = date, Amount = amount });
            else
                spending.FromAccounts[month] = spending.FromAccounts.GetValueOrDefault(month) + amount;
        }

        // The card a recurring expense is charged to; without a chosen one, the first in its currency.
        int? CardOf(RecurringExpense? template)
            => template?.DefaultPaymentMethod != PaymentMethod.CreditCard
                ? null
                : template.DefaultCreditCardBalanceId
                  ?? (balances.FirstOrDefault(b => b.Currency == template.Currency) ?? balances.FirstOrDefault())?.Id;

        var tomorrow = today.AddDays(1);
        foreach (var item in (await _ledger.GetMonthAsync(today.Year, today.Month))
                     .Where(i => i.Source == LedgerSource.RecurringExpense && i.Status == LedgerStatus.Pending))
        {
            var date = item.Date > today ? item.Date : today;
            Add(date, CardOf(recurring.FirstOrDefault(t => t.Id == item.RecurringExpenseId)), item.AmountInBase);
        }

        for (var monthStart = thisMonth; monthStart <= to; monthStart = monthStart.AddMonths(1))
        {
            var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
            var monthEnd = new DateOnly(monthStart.Year, monthStart.Month, daysInMonth);
            var windowStart = tomorrow > monthStart ? tomorrow : monthStart;
            var windowEnd = to < monthEnd ? to : monthEnd;
            if (windowEnd < windowStart)
                continue;

            if (monthStart != thisMonth)
            {
                foreach (var template in recurring)
                foreach (var date in RecurrenceCalculator.GetOccurrences(
                             template.StartDate, template.Frequency, template.EndDate, windowStart, windowEnd))
                    Add(date, CardOf(template), converter!.ToBase(template.Amount, template.Currency, date));
            }

            var days = windowEnd.DayNumber - windowStart.DayNumber + 1;
            foreach (var (categoryId, rate) in AddPlanRates(spending.History, assignedByMonth[monthStart], recurring, converter, monthStart))
            {
                var perDay = rate.Monthly / daysInMonth;
                var shares = origins.GetValueOrDefault(categoryId) ?? new List<(int? BalanceId, decimal Share)> { (null, 1m) };
                foreach (var (balanceId, share) in shares)
                {
                    if (balanceId is null)
                    {
                        Add(windowStart, null, perDay * days * share);
                        continue;
                    }

                    // Day by day, so each purchase falls in its own billing cycle.
                    for (var date = windowStart; date <= windowEnd; date = date.AddDays(1))
                        Add(date, balanceId, perDay * share);
                }
            }
        }

        return spending;
    }

    // ---------- Variables ----------

    /// <summary>
    /// Fills the monthly estimate of variable spending per category (the median of the last 3 full months, or of the
    /// ones there is history for) and returns which part of each category was paid with each card.
    /// </summary>
    private async Task<Dictionary<int, List<(int? BalanceId, decimal Share)>>> LoadHistoryAsync(DateOnly thisMonth, EstimatedSpending spending)
    {
        var historyFrom = thisMonth.AddMonths(-HistoryMonths);
        var system = (await _categories.ListAsync(c => c.IsSystem)).Select(c => c.Id).ToHashSet();
        // Cards that pay interest have it estimated apart, so what the bank charged them is not counted again.
        var withInterest = spending.Cards.SelectMany(c => c.Balances)
            .Where(b => b.AnnualInterestRate > 0)
            .Select(b => (int?)b.Id)
            .ToHashSet();

        // Only what is variable: neither what comes from a recurring expense nor what was marked extraordinary.
        var history = (await _expenses.GetByRangeAsync(historyFrom, thisMonth.AddDays(-1)))
            .Where(e => e.RecurringExpenseId is null && !e.IsExtraordinary
                        && !(system.Contains(e.CategoryId) && withInterest.Contains(e.CreditCardBalanceId)))
            .ToList();
        var origins = new Dictionary<int, List<(int? BalanceId, decimal Share)>>();
        if (history.Count == 0)
            return origins;

        var older = (await _expenses.ListAsync(e => e.Date < historyFrom && e.RecurringExpenseId == null && !e.IsExtraordinary)).Count > 0;
        var first = older ? historyFrom : FirstOfMonth(history.Min(e => e.Date));
        var months = Enumerable.Range(0, HistoryMonths).Select(i => historyFrom.AddMonths(i)).Where(m => m >= first).ToList();

        foreach (var category in history.GroupBy(e => e.CategoryId))
        {
            var monthly = Median(months.Select(m => category.Where(e => FirstOfMonth(e.Date) == m).Sum(e => e.SignedAmountInBase)));
            spending.History[category.Key] = new VariableRate { Monthly = Math.Max(0m, monthly), Basis = VariableBasis.History };

            var paid = category.Where(e => !e.IsRefund).ToList();
            var total = paid.Sum(e => e.AmountInBase);
            if (total > 0)
            {
                origins[category.Key] = paid
                    .GroupBy(e => e.PaymentMethod == PaymentMethod.CreditCard ? e.CreditCardBalanceId : null)
                    .Select(g => (g.Key, g.Sum(e => e.AmountInBase) / total))
                    .ToList();
            }
        }

        return origins;
    }

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2m;
    }

    /// <summary>
    /// History rates plus, for categories without history, the Plan amount minus what the category's
    /// recurring expenses already cover so they are not counted twice.
    /// </summary>
    private static Dictionary<int, VariableRate> AddPlanRates(
        Dictionary<int, VariableRate> history, Dictionary<int, decimal> assigned,
        List<RecurringExpense> recurring, CurrencyConverter? converter, DateOnly month)
    {
        var rates = new Dictionary<int, VariableRate>(history);
        foreach (var (categoryId, amount) in assigned)
        {
            if (rates.ContainsKey(categoryId))
                continue;

            var covered = recurring
                .Where(e => e.CategoryId == categoryId)
                .Sum(e => RecurrenceCalculator.ToMonthlyAmount(converter!.ToBase(e.Amount, e.Currency, month), e.Frequency));

            var monthly = Math.Max(0m, amount - covered);
            if (monthly > 0)
                rates[categoryId] = new VariableRate { Monthly = monthly, Basis = VariableBasis.Plan };
        }

        return rates;
    }

    // ---------- Helpers ----------

    private static void AddItem(Dictionary<int, ForecastItemDto> items, int id, string name, string category, int occurrences, decimal amount)
    {
        if (!items.TryGetValue(id, out var item))
            items[id] = item = new ForecastItemDto { Name = name, CategoryName = category };

        item.Occurrences += occurrences;
        item.Amount = Round(item.Amount + amount);
    }

    private static string CategoryName(Dictionary<int, Category> categories, int id)
        => categories.TryGetValue(id, out var category) ? category.Name : MonthlyLedgerService.NoCategoryName;

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
