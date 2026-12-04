using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Reports;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Where the money went. Spending comes from the same ledger as "Usado" in Inicio, so every breakdown adds up to it.
/// </summary>
public class ReportService
{
    private readonly MonthlyLedgerService _ledger;
    private readonly IncomeService _income;
    private readonly BudgetService _budget;
    private readonly NetWorthService _netWorth;
    private readonly IRepository<Category> _categories;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<CreditCard> _cards;
    private readonly IRepository<CreditCardBalance> _cardBalances;
    private readonly IRepository<CreditCardPayment> _cardPayments;
    private readonly IRepository<Expense> _expenses;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public ReportService(
        MonthlyLedgerService ledger,
        IncomeService income,
        BudgetService budget,
        NetWorthService netWorth,
        IRepository<Category> categories,
        IRepository<Account> accounts,
        IRepository<CreditCard> cards,
        IRepository<CreditCardBalance> cardBalances,
        IRepository<CreditCardPayment> cardPayments,
        IRepository<Expense> expenses,
        IDebtRepository debts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _ledger = ledger;
        _income = income;
        _budget = budget;
        _netWorth = netWorth;
        _categories = categories;
        _accounts = accounts;
        _cards = cards;
        _cardBalances = cardBalances;
        _cardPayments = cardPayments;
        _expenses = expenses;
        _debts = debts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    /// <param name="month">Null for the whole year.</param>
    public async Task<ReportsDto> GetAsync(int year, int? month)
    {
        if (year < 2 || year > 9998 || month is < 1 or > 12)
            throw new ArgumentException("El periodo no es válido.");

        var today = _dateProvider.Today;
        var months = MonthsOf(year, month);
        var previous = month is { } m
            ? new List<DateOnly> { new DateOnly(year, m, 1).AddMonths(-1) }
            : MonthsOf(year - 1, null);

        var items = await SpentAsync(months);
        var before = await SpentAsync(previous);
        var categories = (await _categories.ListAsync()).ToDictionary(c => c.Id);

        var report = new ReportsDto
        {
            Year = year,
            Month = month,
            Used = items.Sum(i => i.AmountInBase),
            PreviousUsed = before.Sum(i => i.AmountInBase)
        };
        foreach (var date in months)
            report.Income += (await _income.GetMonthlyIncomeAsync(date.Year, date.Month)).Total;

        bool IsFinancial(LedgerItem i) => i.CategoryId is { } id && categories.TryGetValue(id, out var c) && c.IsSystem;
        report.Categories = ByCategory(items.Where(i => !IsFinancial(i)), before.Where(i => !IsFinancial(i)), report.Used);
        report.FinancialCosts = ByCategory(items.Where(IsFinancial), before.Where(IsFinancial), report.Used);
        report.Origins = await ByOriginAsync(items, report.Used);
        report.DebtCost = await DebtCostAsync(months, items.Where(IsFinancial), report.Income);

        // The evolutions show the months of the year that already started.
        var yearMonths = MonthsOf(year, null).Where(d => d <= today).ToList();
        foreach (var date in yearMonths)
        {
            var plan = await _budget.GetPlanStatusAsync(date.Year, date.Month);
            report.Savings.Add(new SavingsRowDto
            {
                Year = date.Year,
                Month = date.Month,
                Income = (await _income.GetMonthlyIncomeAsync(date.Year, date.Month)).Total,
                Used = (await _ledger.GetMonthAsync(date.Year, date.Month)).Where(i => i.Status == LedgerStatus.Spent).Sum(i => i.AmountInBase),
                Target = plan.Savings is { Reserve: > 0 } savings ? savings.Reserve : null
            });
        }

        var ends = yearMonths.Select(d => d.AddMonths(1).AddDays(-1)).Select(end => end > today ? today : end).ToList();
        if (ends.Count > 0)
            report.NetWorth = await _netWorth.GetOnAsync(ends);

        report.ExchangeDifferences = await ExchangeDifferencesAsync(months);
        return report;
    }

    private static List<DateOnly> MonthsOf(int year, int? month)
        => month is { } m
            ? new List<DateOnly> { new(year, m, 1) }
            : Enumerable.Range(1, 12).Select(i => new DateOnly(year, i, 1)).ToList();

    private async Task<List<LedgerItem>> SpentAsync(IEnumerable<DateOnly> months)
    {
        var items = new List<LedgerItem>();
        foreach (var date in months)
            items.AddRange((await _ledger.GetMonthAsync(date.Year, date.Month)).Where(i => i.Status == LedgerStatus.Spent));
        return items;
    }

    private static List<SpendingRowDto> ByCategory(IEnumerable<LedgerItem> items, IEnumerable<LedgerItem> before, decimal total)
    {
        var current = items.GroupBy(i => i.CategoryName).ToDictionary(g => g.Key, g => (Amount: g.Sum(i => i.AmountInBase), Color: g.First().CategoryColor));
        var previous = before.GroupBy(i => i.CategoryName).ToDictionary(g => g.Key, g => (Amount: g.Sum(i => i.AmountInBase), Color: g.First().CategoryColor));

        return current.Keys.Union(previous.Keys)
            .Select(name => new SpendingRowDto
            {
                Name = name,
                Color = current.TryGetValue(name, out var now) ? now.Color : previous[name].Color,
                Amount = now.Amount,
                PercentOfTotal = Percent(now.Amount, total),
                Previous = previous.GetValueOrDefault(name).Amount
            })
            .OrderByDescending(r => r.Amount)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<List<OriginRowDto>> ByOriginAsync(List<LedgerItem> items, decimal total)
    {
        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id, a => a.Name);
        var cards = (await _cards.ListAsync()).ToDictionary(c => c.Id, c => c.Name);
        var balances = (await _cardBalances.ListAsync()).ToDictionary(b => b.Id);

        string NameOf(LedgerItem item)
        {
            if (item.CreditCardBalanceId is { } card && balances.TryGetValue(card, out var balance))
                return $"Tarjeta {cards.GetValueOrDefault(balance.CreditCardId)} ({balance.Currency})";
            return item.AccountId is { } account && accounts.TryGetValue(account, out var name) ? name : "Sin especificar";
        }

        return items.GroupBy(NameOf)
            .Select(g => new OriginRowDto { Name = g.Key, Amount = g.Sum(i => i.AmountInBase), PercentOfTotal = Percent(g.Sum(i => i.AmountInBase), total) })
            .OrderByDescending(r => r.Amount)
            .ToList();
    }

    private async Task<DebtCostDto> DebtCostAsync(List<DateOnly> months, IEnumerable<LedgerItem> financial, decimal income)
    {
        var debts = await _debts.GetAllWithPaymentsAsync();
        var converter = await _currency.GetConverterAsync(debts.Select(d => d.Currency));
        var from = months[0];
        var to = months[^1].AddMonths(1).AddDays(-1);

        var cost = new DebtCostDto { CardCosts = financial.Where(i => i.CreditCardBalanceId is not null).Sum(i => i.AmountInBase) };
        foreach (var debt in debts)
        foreach (var payment in debt.Payments.Where(p => p.Date >= from && p.Date <= to))
        {
            cost.LoanInterest += converter.ToBase(payment.InterestPortion, debt.Currency, payment.Date);
            cost.LoanCharges += converter.ToBase(payment.OtherCharges, debt.Currency, payment.Date);
            cost.LoanPrincipal += converter.ToBase(payment.PrincipalPortion, debt.Currency, payment.Date);
        }

        cost.PercentOfIncome = income > 0 ? Percent(cost.TotalCost, income) : null;
        return cost;
    }

    /// <summary>
    /// Payments of foreign currency cards made from an account in the base currency: the rate the bank applied
    /// against the average rate of the purchases made until then.
    /// </summary>
    private async Task<List<ExchangeDifferenceDto>> ExchangeDifferencesAsync(List<DateOnly> months)
    {
        var baseCurrency = await _currency.GetBaseCurrencyAsync();
        var balances = (await _cardBalances.ListAsync()).Where(b => b.Currency != baseCurrency).ToDictionary(b => b.Id);
        if (balances.Count == 0)
            return new();

        var cards = (await _cards.ListAsync()).ToDictionary(c => c.Id, c => c.Name);
        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id, a => a.Currency);
        var purchases = (await _expenses.ListAsync(e => e.CreditCardBalanceId != null)).Where(e => !e.IsRefund).ToList();
        var from = months[0];
        var to = months[^1].AddMonths(1).AddDays(-1);

        var result = new List<ExchangeDifferenceDto>();
        foreach (var payment in (await _cardPayments.ListAsync()).Where(p => p.Date >= from && p.Date <= to).OrderBy(p => p.Date))
        {
            if (!balances.TryGetValue(payment.CreditCardBalanceId, out var balance)
                || accounts.GetValueOrDefault(payment.FromAccountId) != baseCurrency || payment.AmountCredited <= 0)
                continue;

            var bought = purchases.Where(e => e.CreditCardBalanceId == balance.Id && e.Date <= payment.Date).ToList();
            var amount = bought.Sum(e => e.ChargedAmount ?? e.Amount);
            if (amount <= 0)
                continue;

            var purchaseRate = Math.Round(bought.Sum(e => e.AmountInBase) / amount, 4, MidpointRounding.AwayFromZero);
            var paymentRate = Math.Round(payment.AmountDebited / payment.AmountCredited, 4, MidpointRounding.AwayFromZero);
            result.Add(new ExchangeDifferenceDto
            {
                Date = payment.Date,
                CardName = cards.GetValueOrDefault(balance.CreditCardId) ?? string.Empty,
                Currency = balance.Currency,
                Amount = payment.AmountCredited,
                PurchaseRate = purchaseRate,
                PaymentRate = paymentRate,
                Difference = Math.Round(payment.AmountDebited - payment.AmountCredited * purchaseRate, 2, MidpointRounding.AwayFromZero)
            });
        }

        return result;
    }

    private static decimal Percent(decimal part, decimal total)
        => total == 0 ? 0 : Math.Round(part / total * 100m, 1, MidpointRounding.AwayFromZero);
}
