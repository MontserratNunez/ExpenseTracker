using ExpenseTracker.Core.Application.DTOs.Dashboard;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// What is waiting to be confirmed (this month and the last one), and confirming it in one step with the
/// values it proposes. Anything different is confirmed from Gastos or Ingresos.
/// </summary>
public class PendingConfirmationService
{
    private readonly MonthlyLedgerService _ledger;
    private readonly IncomeService _income;
    private readonly ExpenseService _expenses;
    private readonly RecurringExpenseService _recurring;
    private readonly IRepository<Account> _accounts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public PendingConfirmationService(
        MonthlyLedgerService ledger,
        IncomeService income,
        ExpenseService expenses,
        RecurringExpenseService recurring,
        IRepository<Account> accounts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _ledger = ledger;
        _income = income;
        _expenses = expenses;
        _recurring = recurring;
        _accounts = accounts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    public async Task<List<PendingConfirmationDto>> ListAsync()
    {
        var today = _dateProvider.Today;
        var result = new List<PendingConfirmationDto>();

        foreach (var month in new[] { today.AddMonths(-1), today })
        {
            result.AddRange((await _ledger.GetMonthAsync(month.Year, month.Month))
                .Where(i => i.State == OccurrenceState.ToConfirm)
                .Select(i => new PendingConfirmationDto
                {
                    SourceId = i.RecurringExpenseId!.Value,
                    OccurrenceDate = i.OccurrenceDate!.Value,
                    Name = i.Name,
                    Amount = i.Amount,
                    Currency = i.Currency
                }));

            result.AddRange((await _income.GetExpectedAsync(month.Year, month.Month))
                .Where(e => e.State == OccurrenceState.ToConfirm)
                .Select(e => new PendingConfirmationDto
                {
                    IsIncome = true,
                    SourceId = e.IncomeSourceId,
                    OccurrenceDate = e.Date,
                    Name = e.Name,
                    Amount = e.Amount,
                    Currency = e.Currency
                }));
        }

        await ProposeAccountsAsync(result);
        return result.OrderBy(p => p.OccurrenceDate).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Task ConfirmAsync(PendingConfirmationDto item)
        => item.IsIncome ? ConfirmIncomeAsync(item) : ConfirmExpenseAsync(item);

    private async Task ConfirmExpenseAsync(PendingConfirmationDto item)
    {
        var template = await _recurring.GetByIdAsync(item.SourceId)
            ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        var account = await ProposedAccountAsync(item, "Gastos");

        await _expenses.CreateAsync(new ExpenseInput
        {
            Name = template.Name,
            Amount = template.Amount,
            Currency = template.Currency,
            CategoryId = template.CategoryId,
            Date = item.OccurrenceDate,
            PaymentMethod = template.DefaultPaymentMethod,
            AccountId = account.Id,
            RecurringExpenseId = template.Id,
            OccurrenceDate = item.OccurrenceDate
        });
    }

    private async Task ConfirmIncomeAsync(PendingConfirmationDto item)
    {
        var date = item.OccurrenceDate;
        var expected = (await _income.GetExpectedAsync(date.Year, date.Month))
            .FirstOrDefault(e => e.IncomeSourceId == item.SourceId && e.Date == date)
            ?? throw new InvalidOperationException("Ese ingreso ya no está por confirmar.");
        var account = await ProposedAccountAsync(item, "Ingresos");

        var amount = account.Currency == expected.Currency
            ? expected.Amount
            : Math.Round(expected.AmountInBase / await _currency.GetRateAsync(account.Currency, date), 2, MidpointRounding.AwayFromZero);

        await _income.CreateAsync(new IncomeInput
        {
            Description = expected.Name,
            Amount = amount,
            AccountId = account.Id,
            Date = date,
            IncomeSourceId = expected.IncomeSourceId,
            OccurrenceDate = date
        });
    }

    // The usual account; an income without one goes to the day-to-day account when there is only one.
    // A recurring expense paid with a card needs the card to be chosen, so it has no proposal.
    private async Task ProposeAccountsAsync(List<PendingConfirmationDto> items)
    {
        var accounts = await _accounts.ListAsync(a => a.IsActive);
        var operating = accounts.Where(a => a.Purpose == AccountPurpose.Operating).ToList();
        var incomes = new Dictionary<(int, DateOnly), int?>();
        foreach (var month in items.Where(i => i.IsIncome).Select(i => new DateOnly(i.OccurrenceDate.Year, i.OccurrenceDate.Month, 1)).Distinct())
        foreach (var expected in await _income.GetExpectedAsync(month.Year, month.Month))
            incomes[(expected.IncomeSourceId, expected.Date)] = expected.DefaultAccountId;

        foreach (var item in items)
        {
            Account? account;
            if (item.IsIncome)
            {
                var usual = incomes.GetValueOrDefault((item.SourceId, item.OccurrenceDate));
                account = accounts.FirstOrDefault(a => a.Id == usual) ?? (operating.Count == 1 ? operating[0] : null);
            }
            else
            {
                var template = await _recurring.GetByIdAsync(item.SourceId);
                account = template is null || template.DefaultPaymentMethod == PaymentMethod.CreditCard
                    ? null
                    : accounts.FirstOrDefault(a => a.Id == template.DefaultAccountId);
            }

            item.AccountId = account?.Id;
            item.AccountName = account?.Name;
        }
    }

    private async Task<Account> ProposedAccountAsync(PendingConfirmationDto item, string page)
        => (item.AccountId is { } id ? await _accounts.GetByIdAsync(id) : null)
           ?? throw new InvalidOperationException($"No tiene una cuenta habitual: confírmalo en {page} para elegirla.");
}
