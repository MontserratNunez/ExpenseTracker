using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Dashboard;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>"Your money today": balances minus what the cards are owed and what is committed, and the net worth.</summary>
public class MoneyTodayService
{
    private readonly AccountService _accounts;
    private readonly AccountBalanceService _balances;
    private readonly CreditCardService _cards;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public MoneyTodayService(
        AccountService accounts,
        AccountBalanceService balances,
        CreditCardService cards,
        IDebtRepository debts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _accounts = accounts;
        _balances = balances;
        _cards = cards;
        _debts = debts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    /// <param name="month">The movements of the current month, for what is committed.</param>
    public async Task<MoneyTodayDto> GetAsync(IEnumerable<LedgerItem> month)
    {
        var today = _dateProvider.Today;
        var previousEnd = new DateOnly(today.Year, today.Month, 1).AddDays(-1);

        var accounts = await _accounts.ListAsync();
        var cards = await _cards.ListAsync();
        var debts = await _debts.GetAllWithPaymentsAsync();
        var converter = await _currency.GetConverterAsync(accounts.Select(a => a.Currency)
            .Concat(cards.SelectMany(c => c.Balances).Select(b => b.Currency))
            .Concat(debts.Select(d => d.Currency)));

        var money = new MoneyTodayDto
        {
            Operating = accounts.Where(a => a.Purpose == AccountPurpose.Operating).Sum(a => converter.ToBase(a.Balance, a.Currency, today)),
            Savings = accounts.Where(a => a.Purpose == AccountPurpose.Savings).Sum(a => converter.ToBase(a.Balance, a.Currency, today)),
            Commitments = month
                .Where(i => i.Status == LedgerStatus.Pending && i.PaymentMethod != PaymentMethod.CreditCard)
                .Sum(i => i.AmountInBase)
        };

        foreach (var card in cards.Where(c => c.IsActive))
        foreach (var balance in card.Balances)
        {
            money.CardDebt += converter.ToBase(balance.Debt, balance.Currency, today);
            // A refund after the cut can leave less debt than what the statement asked.
            var toPay = Math.Min(balance.ToPay, Math.Max(0m, balance.Debt));
            money.CardAtCut += converter.ToBase(toPay, balance.Currency, today);
            money.Cards.Add(new DashboardCardDto
            {
                CardId = card.Id,
                Name = card.Name,
                Currency = balance.Currency,
                Debt = balance.Debt,
                ToPay = toPay,
                ToPayInBase = converter.ToBase(toPay, balance.Currency, today),
                DueDate = balance.DueDate,
                DueSoon = toPay > 0 && balance.Alerts.Contains(CardAlert.PaymentSoon),
                Overdue = toPay > 0 && balance.Alerts.Contains(CardAlert.PaymentOverdue)
            });
        }

        // Loans: what is left of each, today and at the end of last month.
        var loansNow = debts.Sum(d => converter.ToBase(d.GetRemainingBalance(), d.Currency, today));
        var loansBefore = debts
            .Where(d => d.StartDate <= previousEnd)
            .Sum(d => converter.ToBase(
                d.OriginalAmount - d.InitialPaidAmount - d.Payments.Where(p => p.Date <= previousEnd).Sum(p => p.PrincipalPortion),
                d.Currency, previousEnd));

        var currencies = accounts.ToDictionary(a => a.Id, a => a.Currency);
        var accountsBefore = (await _balances.GetBalancesAsync(previousEnd))
            .Sum(b => converter.ToBase(b.Value, currencies[b.Key], previousEnd));
        var cardCurrencies = cards.SelectMany(c => c.Balances).ToDictionary(b => b.Id, b => b.Currency);
        var cardsBefore = (await _cards.GetDebtsOnAsync(previousEnd))
            .Sum(d => converter.ToBase(d.Value, cardCurrencies[d.Key], previousEnd));

        money.NetWorth = money.Operating + money.Savings - money.CardDebt - loansNow;
        money.NetWorthChange = money.NetWorth - (accountsBefore - cardsBefore - loansBefore);
        money.HasData = money.Operating != 0 || money.Savings != 0 || money.Commitments != 0 || money.Cards.Count > 0 || debts.Count > 0;
        return money;
    }
}
