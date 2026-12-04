using ExpenseTracker.Core.Application.DTOs.Reports;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>Accounts minus cards minus loans on a date, converted with the rate of that date.</summary>
public class NetWorthService
{
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<CreditCardBalance> _cardBalances;
    private readonly AccountBalanceService _balances;
    private readonly CreditCardService _cards;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;

    public NetWorthService(
        IRepository<Account> accounts,
        IRepository<CreditCardBalance> cardBalances,
        AccountBalanceService balances,
        CreditCardService cards,
        IDebtRepository debts,
        CurrencyService currency)
    {
        _accounts = accounts;
        _cardBalances = cardBalances;
        _balances = balances;
        _cards = cards;
        _debts = debts;
        _currency = currency;
    }

    public async Task<List<NetWorthRowDto>> GetOnAsync(IReadOnlyCollection<DateOnly> dates)
    {
        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id, a => a.Currency);
        var cards = (await _cardBalances.ListAsync()).ToDictionary(b => b.Id, b => b.Currency);
        var debts = await _debts.GetAllWithPaymentsAsync();
        var converter = await _currency.GetConverterAsync(accounts.Values.Concat(cards.Values).Concat(debts.Select(d => d.Currency)));
        var balances = await _balances.GetBalancesByDateAsync(dates);

        var rows = new List<NetWorthRowDto>();
        foreach (var date in dates)
        {
            var owed = await _cards.GetDebtsOnAsync(date);
            rows.Add(new NetWorthRowDto
            {
                Year = date.Year,
                Month = date.Month,
                Accounts = balances[date].Sum(b => converter.ToBase(b.Value, accounts[b.Key], date)),
                Cards = owed.Sum(d => converter.ToBase(d.Value, cards[d.Key], date)),
                Loans = debts.Where(d => d.StartDate <= date).Sum(d => converter.ToBase(
                    d.OriginalAmount - d.InitialPaidAmount - d.Payments.Where(p => p.Date <= date).Sum(p => p.PrincipalPortion),
                    d.Currency, date))
            });
        }

        return rows;
    }
}
