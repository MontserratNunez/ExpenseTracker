using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>A purchase expected to be charged to a card balance (base currency).</summary>
public class CardPurchase
{
    public int BalanceId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>A statement to come: what would be paid and what the unpaid part would cost (base currency).</summary>
public class CardStatementProjection
{
    public int BalanceId { get; set; }
    public DateOnly StatementDate { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Payment { get; set; }

    /// <summary>Interest on what is left unpaid; the bank charges it in the next statement.</summary>
    public decimal Interest { get; set; }

    public DateOnly InterestDate { get; set; }
}

/// <summary>
/// Projects the statements of each card. The first one is what is left of the last statement; the next one is the
/// cycle in course plus the purchases expected up to its cut. A user who usually pays less than the statement keeps
/// doing so, and the unpaid part pays interest.
/// </summary>
public class CardProjectionService
{
    private const int CyclesToJudge = 3;

    private readonly CreditCardService _cards;
    private readonly IRepository<CreditCardPayment> _payments;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public CardProjectionService(
        CreditCardService cards, IRepository<CreditCardPayment> payments, CurrencyService currency, IDateProvider dateProvider)
    {
        _cards = cards;
        _payments = payments;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    public async Task<List<CreditCardDto>> GetActiveCardsAsync()
        => (await _cards.ListAsync()).Where(c => c.IsActive).ToList();

    /// <summary>The statements that close up to <paramref name="to"/>, plus what is left of the last one.</summary>
    public async Task<List<CardStatementProjection>> ProjectAsync(
        List<CreditCardDto> cards, List<CardPurchase> purchases, DateOnly to)
    {
        var result = new List<CardStatementProjection>();
        if (cards.Count == 0)
            return result;

        var today = _dateProvider.Today;
        var converter = await _currency.GetConverterAsync(cards.SelectMany(c => c.Balances).Select(b => b.Currency));
        var payments = await _payments.ListAsync();
        var debtsByDate = new Dictionary<DateOnly, Dictionary<int, decimal>>();

        foreach (var card in cards)
        foreach (var balance in card.Balances)
        {
            var paidShare = await UsualPaidShareAsync(card, balance, payments, debtsByDate);
            var monthlyRate = (balance.AnnualInterestRate ?? 0m) / 100m / 12m;
            var carried = 0m;

            CardStatementProjection Statement(DateOnly closing, decimal amount)
            {
                var payment = Round(amount * paidShare);
                var unpaid = amount - payment;
                var interest = Round(unpaid * monthlyRate);
                carried = unpaid + interest;
                return new CardStatementProjection
                {
                    BalanceId = balance.Id,
                    StatementDate = closing,
                    DueDate = CreditCardCycle.DueDate(closing, card.StatementDay, card.DueDay),
                    Payment = payment,
                    Interest = interest,
                    InterestDate = CreditCardCycle.Next(closing, card.StatementDay)
                };
            }

            // What is left of the last statement.
            var toPay = Math.Max(0m, Math.Min(balance.ToPay, balance.Debt));
            if (toPay > 0)
                result.Add(Statement(balance.LastStatementDate, converter.ToBase(toPay, balance.Currency, today)));

            var inCourse = converter.ToBase(Math.Max(0m, balance.Debt - toPay), balance.Currency, today);
            var previous = balance.LastStatementDate;
            for (var closing = balance.NextStatementDate; closing <= to; closing = CreditCardCycle.Next(closing, card.StatementDay))
            {
                var bought = purchases
                    .Where(p => p.BalanceId == balance.Id && p.Date > previous && p.Date <= closing)
                    .Sum(p => p.Amount);
                var amount = Round(carried + inCourse + bought);
                carried = 0m;
                inCourse = 0m;
                previous = closing;
                if (amount > 0)
                    result.Add(Statement(closing, amount));
            }
        }

        return result;
    }

    /// <summary>
    /// 1 when the statements are usually paid in full. Otherwise, the share that was paid on average in the last
    /// cycles whose due date passed.
    /// </summary>
    private async Task<decimal> UsualPaidShareAsync(
        CreditCardDto card, CreditCardBalanceDto balance, List<CreditCardPayment> payments,
        Dictionary<DateOnly, Dictionary<int, decimal>> debtsByDate)
    {
        if (balance.AnnualInterestRate is not > 0)
            return 1m;

        var today = _dateProvider.Today;
        var shares = new List<decimal>();
        var closing = balance.LastStatementDate;
        for (var i = 0; i <= CyclesToJudge && shares.Count < CyclesToJudge; i++, closing = CreditCardCycle.Previous(closing, card.StatementDay))
        {
            var due = CreditCardCycle.DueDate(closing, card.StatementDay, card.DueDay);
            if (due >= today || closing < balance.OpeningDate)
                continue;

            if (!debtsByDate.TryGetValue(closing, out var debts))
                debtsByDate[closing] = debts = await _cards.GetDebtsOnAsync(closing);
            var owed = debts.GetValueOrDefault(balance.Id);
            if (owed <= 0)
                continue;

            var paid = payments
                .Where(p => p.CreditCardBalanceId == balance.Id && p.Date > closing && p.Date <= due)
                .Sum(p => p.AmountCredited);
            shares.Add(Math.Min(1m, paid / owed));
        }

        var usuallyPartial = shares.Count(s => s < 1m) * 2 > shares.Count;
        return usuallyPartial ? shares.Average() : 1m;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
