using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Central service (rule 5.2): every movement of a month, as Spent or Pending.
/// Used by Expenses, Dashboard, Plan and Forecast.
/// Spent is what really happened. An occurrence of a recurring expense is only expected until it is confirmed:
/// it counts as Pending (and "to confirm" once its date arrived); a skipped one counts for nothing.
/// </summary>
public class MonthlyLedgerService
{
    public const string NoCategoryName = "Sin categoría";
    public const string DebtsCategoryName = "Deudas";
    private const string DebtsCategoryColor = "#6F42C1";
    private const string DebtsCategoryIcon = "bank";

    private readonly IExpenseRepository _expenses;
    private readonly IRecurringExpenseRepository _recurring;
    private readonly IDebtRepository _debts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public MonthlyLedgerService(
        IExpenseRepository expenses,
        IRecurringExpenseRepository recurring,
        IDebtRepository debts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _expenses = expenses;
        _recurring = recurring;
        _debts = debts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    public async Task<List<LedgerItem>> GetMonthAsync(int year, int month)
    {
        if (year < 1 || year > 9999 || month < 1 || month > 12)
            throw new ArgumentException("El mes no es válido.");

        var from = new DateOnly(year, month, 1);
        var to = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var today = _dateProvider.Today;

        var real = await _expenses.GetByRangeAsync(from, to);
        var confirmed = await _expenses.GetOccurrencesAsync(from, to);
        var templates = await _recurring.GetActiveAsync(from, to);
        var skipped = await _recurring.GetSkippedAsync(from, to);
        var debts = await _debts.GetAllWithPaymentsAsync();

        // Rates are loaded once, and only when something needs converting. With everything in the
        // base currency this costs a single query (the settings).
        CurrencyConverter? converter = null;
        if (templates.Count > 0 || debts.Count > 0)
        {
            var currencies = templates.Select(e => e.Currency).Concat(debts.Select(d => d.Currency));
            converter = await _currency.GetConverterAsync(currencies);
        }

        var items = new List<LedgerItem>();

        foreach (var expense in real)
        {
            items.Add(ToItem(expense));
        }

        // Occurrences that nobody confirmed or skipped are expected.
        var handled = confirmed.Select(e => (e.RecurringExpenseId, e.OccurrenceDate))
            .Concat(skipped.Where(s => s.RecurringExpenseId is not null).Select(s => (s.RecurringExpenseId, (DateOnly?)s.OccurrenceDate)))
            .ToHashSet();

        foreach (var template in templates)
        {
            foreach (var date in RecurrenceCalculator.GetOccurrences(template.StartDate, template.Frequency, template.EndDate, from, to))
            {
                if (handled.Contains((template.Id, (DateOnly?)date)))
                    continue;

                items.Add(ToExpectedItem(template, date, today, converter!.ToBase(template.Amount, template.Currency, date)));
            }
        }

        foreach (var debt in debts)
        {
            AddDebtItems(items, debt, from, to, today, converter!);
        }

        return items.OrderBy(i => i.Date).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The month an occurrence is attributed to is the one of the date it was paid, not the one it was expected.</summary>
    private static LedgerItem ToItem(Expense expense)
    {
        var sign = expense.IsRefund ? -1m : 1m;
        return new LedgerItem
        {
            Date = expense.Date,
            Name = expense.Name,
            Source = expense.RecurringExpenseId is null ? LedgerSource.OneTimeExpense : LedgerSource.RecurringExpense,
            Status = LedgerStatus.Spent,
            SourceId = expense.Id,
            CategoryId = expense.CategoryId,
            CategoryName = expense.Category?.Name ?? NoCategoryName,
            CategoryColor = expense.Category?.Color ?? "#6C757D",
            CategoryIcon = expense.Category?.Icon,
            Amount = sign * expense.Amount,
            Currency = expense.Currency,
            AmountInBase = sign * expense.AmountInBase,
            PaymentMethod = expense.PaymentMethod,
            AccountId = expense.AccountId,
            CreditCardBalanceId = expense.CreditCardBalanceId,
            IsRefund = expense.IsRefund,
            IsExtraordinary = expense.IsExtraordinary,
            RecurringExpenseId = expense.RecurringExpenseId,
            OccurrenceDate = expense.OccurrenceDate,
            Notes = expense.Notes
        };
    }

    private static LedgerItem ToExpectedItem(RecurringExpense template, DateOnly date, DateOnly today, decimal amountInBase) => new()
    {
        Date = date,
        Name = template.Name,
        Source = LedgerSource.RecurringExpense,
        Status = LedgerStatus.Pending,
        SourceId = template.Id,
        CategoryId = template.CategoryId,
        CategoryName = template.Category?.Name ?? NoCategoryName,
        CategoryColor = template.Category?.Color ?? "#6C757D",
        CategoryIcon = template.Category?.Icon,
        Amount = template.Amount,
        Currency = template.Currency,
        AmountInBase = amountInBase,
        Frequency = template.Frequency,
        PaymentMethod = template.DefaultPaymentMethod,
        AccountId = template.DefaultAccountId,
        RecurringExpenseId = template.Id,
        OccurrenceDate = date,
        State = date <= today ? OccurrenceState.ToConfirm : OccurrenceState.Scheduled
    };

    // Registered payments are Spent. If the month has no payment for the debt, its installment
    // is Pending (only from the current month on, following the amortization schedule).
    private static void AddDebtItems(List<LedgerItem> items, Debt debt, DateOnly from, DateOnly to, DateOnly today, CurrencyConverter converter)
    {
        var payments = debt.Payments.Where(p => p.Date >= from && p.Date <= to).ToList();
        foreach (var payment in payments)
        {
            items.Add(new LedgerItem
            {
                Date = payment.Date,
                Name = $"Pago: {debt.Name}",
                Source = LedgerSource.DebtPayment,
                Status = LedgerStatus.Spent,
                SourceId = debt.Id,
                CategoryName = DebtsCategoryName,
                CategoryColor = DebtsCategoryColor,
                CategoryIcon = DebtsCategoryIcon,
                Amount = payment.Amount,
                Currency = debt.Currency,
                AmountInBase = converter.ToBase(payment.Amount, debt.Currency, payment.Date),
                AccountId = payment.FromAccountId,
                Notes = payment.Notes
            });
        }

        if (payments.Count > 0 || debt.IsClosed || to < new DateOnly(today.Year, today.Month, 1))
            return;

        var installment = AmortizationCalculator.ForDebt(debt, today)
            .Rows.FirstOrDefault(r => r.Date >= from && r.Date <= to);
        if (installment is null)
            return;

        items.Add(new LedgerItem
        {
            Date = installment.Date,
            Name = $"Cuota: {debt.Name}",
            Source = LedgerSource.DebtInstallment,
            Status = LedgerStatus.Pending,
            SourceId = debt.Id,
            CategoryName = DebtsCategoryName,
            CategoryColor = DebtsCategoryColor,
            CategoryIcon = DebtsCategoryIcon,
            Amount = installment.Payment,
            Currency = debt.Currency,
            AmountInBase = converter.ToBase(installment.Payment, debt.Currency, installment.Date)
        });
    }
}
