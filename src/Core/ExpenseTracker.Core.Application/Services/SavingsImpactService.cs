using ExpenseTracker.Core.Application.DTOs.Budget;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Interfaces;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Tells, before saving an expense, what it does to the savings of its month. It only informs:
/// the expense can always be saved.
/// </summary>
public class SavingsImpactService
{
    private readonly BudgetService _budget;
    private readonly IExpenseRepository _expenses;
    private readonly IRecurringExpenseRepository _recurring;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public SavingsImpactService(
        BudgetService budget,
        IExpenseRepository expenses,
        IRecurringExpenseRepository recurring,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _budget = budget;
        _expenses = expenses;
        _recurring = recurring;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    /// <param name="editingId">The expense being edited, whose current amount no longer counts.</param>
    public async Task<SavingsImpactDto> PreviewAsync(ExpenseInput input, int? editingId = null)
    {
        var result = new SavingsImpactDto();
        var today = _dateProvider.Today;
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var month = new DateOnly(input.Date.Year, input.Date.Month, 1);
        if (month < currentMonth)
            return result; // a closed month has nothing left to protect

        var status = await _budget.GetPlanStatusAsync(month.Year, month.Month);
        if (status.Savings is not { } before)
            return result;

        var converter = await _currency.GetConverterAsync();
        var monthEnd = month.AddMonths(1).AddDays(-1);
        bool InMonth(DateOnly date) => date >= month && date <= monthEnd;

        // What the expense adds: it was expected before when it confirms an occurrence of a recurring expense.
        var added = InMonth(input.Date)
            ? (input.IsRefund ? -1m : 1m) * converter.ToBase(input.Amount, input.Currency, input.Date)
            : 0m;

        var expectedPending = 0m;
        if (input.RecurringExpenseId is { } templateId && input.OccurrenceDate is { } occurrence && InMonth(occurrence)
            && await _recurring.GetByIdAsync(templateId) is { } template)
            expectedPending = converter.ToBase(template.Amount, template.Currency, occurrence);

        var old = editingId is { } id ? await _expenses.GetByIdAsync(id) : null;
        var removed = old is not null && InMonth(old.Date) ? old.SignedAmountInBase : 0m;

        var after = SavingsReserveCalculator.Calculate(
            before.Income, before.Reserve,
            before.Used - removed + added,
            before.Pending - expectedPending,
            status.AlertThresholdPercent);

        if (after.Income == 0m)
            return result;

        var baseCurrency = converter.BaseCurrency;
        if (before.Margin >= 0m && after.UsedSavings > 0m)
            result.Warning = $"Este gasto usa {MoneyFormatter.Format(after.UsedSavings, baseCurrency)} de tu ahorro. ¿Guardar igual?";

        result.Effect = after.State is SavingsState.OnPlan or SavingsState.NearSavings
            ? $"Te quedan {MoneyFormatter.Format(after.Margin, baseCurrency)} dentro del plan."
            : SavingsReserveCalculator.Message(after, baseCurrency);
        return result;
    }
}
