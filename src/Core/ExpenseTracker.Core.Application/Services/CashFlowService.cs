using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Forecast;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Estimated cash flow: whether the money in the day-to-day accounts is enough, month by month. A card purchase is
/// not money out until its statement is paid.
/// </summary>
public class CashFlowService
{
    private readonly ForecastService _forecast;
    private readonly CardProjectionService _cards;
    private readonly AccountService _accounts;
    private readonly IncomeService _income;
    private readonly IRepository<Income> _incomes;
    private readonly MonthlyLedgerService _ledger;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;
    private readonly CertificateService? _certificates;

    public CashFlowService(
        ForecastService forecast,
        CardProjectionService cards,
        AccountService accounts,
        IncomeService income,
        IRepository<Income> incomes,
        MonthlyLedgerService ledger,
        IDebtRepository debts,
        CurrencyService currency,
        IDateProvider dateProvider,
        CertificateService? certificates = null)
    {
        _forecast = forecast;
        _cards = cards;
        _accounts = accounts;
        _income = income;
        _incomes = incomes;
        _ledger = ledger;
        _debts = debts;
        _currency = currency;
        _dateProvider = dateProvider;
        _certificates = certificates;
    }

    public async Task<CashFlowDto> GetAsync()
    {
        var today = _dateProvider.Today;
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var to = new DateOnly(today.Year + 1, 12, 31);

        var accounts = await _accounts.ListAsync();
        var debts = await _debts.GetAllWithPaymentsAsync();
        var converter = await _currency.GetConverterAsync(accounts.Select(a => a.Currency).Concat(debts.Select(d => d.Currency)));
        var savings = accounts.Where(a => a.Purpose == AccountPurpose.Savings).Select(a => a.Id).ToHashSet();

        var result = new CashFlowDto
        {
            StartBalance = accounts.Where(a => a.Purpose == AccountPurpose.Operating)
                .Sum(a => converter.ToBase(a.Balance, a.Currency, today))
        };

        var spending = await _forecast.GetSpendingAsync(to);
        var statements = await _cards.ProjectAsync(spending.Cards, spending.CardPurchases, to);
        var schedules = debts.Select(d => (Debt: d, Rows: AmortizationCalculator.ForDebt(d, today).Rows)).ToList();
        var registered = await _incomes.ListAsync(i => i.Date > today && i.Date <= to);

        // Interest paid to day-to-day accounts and the money that comes back at a maturity.
        var certificateCash = _certificates is null ? new() : await _certificates.GetExpectedCashAsync(today.AddDays(1), to);
        var cashConverter = await _currency.GetConverterAsync(certificateCash.Select(c => c.Currency));

        var opening = result.StartBalance;
        for (var start = thisMonth; start <= to; start = start.AddMonths(1))
        {
            var end = start.AddMonths(1).AddDays(-1);
            var isCurrent = start == thisMonth;

            // Expected and not confirmed yet: in the current month, also what is already late.
            var income = (await _income.GetExpectedAsync(start.Year, start.Month))
                .Where(e => e.State is OccurrenceState.Scheduled or OccurrenceState.ToConfirm)
                .Where(e => e.DefaultAccountId is not { } id || !savings.Contains(id))
                .Sum(e => e.AmountInBase)
                + registered.Where(i => i.Date >= start && i.Date <= end && !savings.Contains(i.AccountId)).Sum(i => i.AmountInBase)
                + certificateCash.Where(c => c.Date >= start && c.Date <= end && (c.AccountId is not { } paid || !savings.Contains(paid)))
                    .Sum(c => cashConverter.ToBase(c.Amount, c.Currency, today));

            var loans = isCurrent
                ? (await _ledger.GetMonthAsync(start.Year, start.Month))
                    .Where(i => i.Source == LedgerSource.DebtInstallment && i.Status == LedgerStatus.Pending)
                    .Sum(i => i.AmountInBase)
                : schedules.Sum(s => s.Rows.Where(r => r.Date >= start && r.Date <= end)
                    .Sum(r => converter.ToBase(r.Payment, s.Debt.Currency, r.Date)));

            // An overdue statement is paid now.
            var cardPayments = statements
                .Where(s => s.DueDate <= end && (isCurrent || s.DueDate >= start))
                .Sum(s => s.Payment);

            var month = new CashFlowMonthDto
            {
                Year = start.Year,
                Month = start.Month,
                Opening = opening,
                Income = Round(income),
                Expenses = Round(spending.FromAccounts.GetValueOrDefault(start)),
                Loans = Round(loans),
                CardPayments = Round(cardPayments)
            };
            result.Months.Add(month);
            opening = month.Closing;
        }

        return result;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
