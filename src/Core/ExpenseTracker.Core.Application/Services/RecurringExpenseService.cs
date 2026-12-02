using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Templates of expenses that repeat. An occurrence is only expected: confirming it creates a real expense
/// (see <see cref="ExpenseService"/>), skipping it says it does not apply that time.
/// </summary>
public class RecurringExpenseService
{
    private readonly IRecurringExpenseRepository _templates;
    private readonly IExpenseRepository _expenses;
    private readonly IRepository<SkippedOccurrence> _skipped;
    private readonly IRepository<Category> _categories;
    private readonly IRepository<Account> _accounts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public RecurringExpenseService(
        IRecurringExpenseRepository templates,
        IExpenseRepository expenses,
        IRepository<SkippedOccurrence> skipped,
        IRepository<Category> categories,
        IRepository<Account> accounts,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _templates = templates;
        _expenses = expenses;
        _skipped = skipped;
        _categories = categories;
        _accounts = accounts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    // ---------- Templates ----------

    /// <summary>Active ones first, then by name.</summary>
    public async Task<List<RecurringExpenseDto>> ListAsync()
    {
        var items = await _templates.ListAsync();
        var today = _dateProvider.Today;
        var result = new List<RecurringExpenseDto>();
        foreach (var template in items)
            result.Add(ToDto(template, await NextDateAsync(template, today)));

        return result
            .OrderByDescending(t => t.IsActive && (t.EndDate is null || t.EndDate >= today))
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<RecurringExpenseDto?> GetByIdAsync(int id)
    {
        var template = await _templates.GetByIdAsync(id);
        return template is null ? null : ToDto(template, await NextDateAsync(template, _dateProvider.Today));
    }

    public async Task<RecurringExpenseDto> CreateAsync(RecurringExpenseInput input)
    {
        await ValidateAsync(input, previousCategoryId: null);

        var entity = new RecurringExpense();
        Apply(entity, input);
        await _templates.AddAsync(entity);
        return ToDto(entity, await NextDateAsync(entity, _dateProvider.Today));
    }

    public async Task<RecurringExpenseDto> UpdateAsync(int id, RecurringExpenseInput input)
    {
        var entity = await _templates.GetByIdAsync(id) ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        await ValidateAsync(input, previousCategoryId: entity.CategoryId);

        Apply(entity, input);
        await _templates.UpdateAsync(entity);
        return ToDto(entity, await NextDateAsync(entity, _dateProvider.Today));
    }

    /// <summary>Stops it from today on and keeps what was already confirmed.</summary>
    public async Task EndAsync(int id)
    {
        var entity = await _templates.GetByIdAsync(id) ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        var today = _dateProvider.Today;
        if (entity.StartDate > today)
            throw new InvalidOperationException("El gasto aún no ha comenzado; elimínelo en lugar de finalizarlo.");
        if (entity.EndDate is not null && entity.EndDate <= today)
            return;

        entity.EndDate = today;
        await _templates.UpdateAsync(entity);
    }

    /// <summary>Deletes the template. The expenses it already confirmed stay: they are real.</summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await _templates.GetByIdAsync(id) ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        await _templates.DeleteAsync(entity);
    }

    // ---------- Occurrences ----------

    /// <summary>Says it does not apply that time: it stops counting and is not asked for again.</summary>
    public async Task SkipAsync(int templateId, DateOnly occurrenceDate)
    {
        var template = await _templates.GetByIdAsync(templateId) ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        if (!IsOccurrence(template, occurrenceDate))
            throw new InvalidOperationException("Esa fecha no corresponde a una ocurrencia del gasto recurrente.");
        if ((await _expenses.GetOccurrencesAsync(occurrenceDate, occurrenceDate)).Any(e => e.RecurringExpenseId == templateId))
            throw new InvalidOperationException("Esa ocurrencia ya está confirmada.");
        if ((await _templates.GetSkippedAsync(occurrenceDate, occurrenceDate)).Any(s => s.RecurringExpenseId == templateId))
            return;

        await _skipped.AddAsync(new SkippedOccurrence { RecurringExpenseId = templateId, OccurrenceDate = occurrenceDate });
    }

    /// <summary>Undoes a skip: the occurrence is expected again.</summary>
    public async Task UnskipAsync(int templateId, DateOnly occurrenceDate)
    {
        foreach (var skip in (await _templates.GetSkippedAsync(occurrenceDate, occurrenceDate)).Where(s => s.RecurringExpenseId == templateId))
            await _skipped.DeleteAsync(skip);
    }

    /// <summary>
    /// Confirms by itself the occurrences of the templates marked for it whose date arrived, once each.
    /// Only those from the day the template was created on: an old start date does not fill the past.
    /// Returns how many were confirmed.
    /// </summary>
    public async Task<int> AutoConfirmDueAsync()
    {
        var today = _dateProvider.Today;
        var auto = (await _templates.ListAsync(t => t.AutoConfirm && t.IsActive && t.StartDate <= today)).ToList();
        if (auto.Count == 0)
            return 0;

        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id);
        var created = 0;
        foreach (var template in auto)
        {
            // The origin it proposes has to be usable: otherwise the occurrence waits for the user.
            if (template.DefaultAccountId is not { } accountId || !accounts.TryGetValue(accountId, out var account) || !account.IsActive
                || template.DefaultPaymentMethod is not (PaymentMethod.BankAccount or PaymentMethod.Cash))
                continue;

            var since = template.StartDate;
            var createdOn = DateOnly.FromDateTime(template.CreatedAtUtc.ToLocalTime());
            if (createdOn > since)
                since = createdOn;

            var occurrences = RecurrenceCalculator.GetOccurrences(template.StartDate, template.Frequency, template.EndDate, since, today);
            if (occurrences.Count == 0)
                continue;

            var first = occurrences[0];
            var handled = (await _expenses.GetOccurrencesAsync(first, today)).Where(e => e.RecurringExpenseId == template.Id)
                .Select(e => e.OccurrenceDate).Concat(
                    (await _templates.GetSkippedAsync(first, today)).Where(s => s.RecurringExpenseId == template.Id).Select(s => (DateOnly?)s.OccurrenceDate))
                .ToHashSet();

            foreach (var date in occurrences.Where(d => !handled.Contains(d) && d >= account.OpeningDate))
            {
                var inBase = await _currency.ConvertToBaseAsync(template.Amount, template.Currency, date);
                var expense = new Expense
                {
                    Name = template.Name,
                    Amount = template.Amount,
                    Currency = template.Currency,
                    AmountInBase = inBase,
                    ExchangeRateUsed = await _currency.GetRateAsync(template.Currency, date),
                    Date = date,
                    CategoryId = template.CategoryId,
                    PaymentMethod = template.DefaultPaymentMethod,
                    AccountId = account.Id,
                    RecurringExpenseId = template.Id,
                    OccurrenceDate = date
                };

                if (account.Currency != template.Currency)
                    expense.ChargedAmount = Math.Round(inBase / await _currency.GetRateAsync(account.Currency, date), 2, MidpointRounding.AwayFromZero);

                try
                {
                    await _expenses.AddAsync(expense);
                    created++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Another circuit confirmed it first (the unique occurrence index): nothing to do.
                }
            }
        }

        return created;
    }

    // ---------- Helpers ----------

    private static bool IsOccurrence(RecurringExpense template, DateOnly date)
        => RecurrenceCalculator.GetOccurrences(template.StartDate, template.Frequency, template.EndDate, date, date).Count > 0;

    /// <summary>The next occurrence from today that is neither confirmed nor skipped (or the one that is due).</summary>
    private async Task<DateOnly?> NextDateAsync(RecurringExpense template, DateOnly today)
    {
        if (!template.IsActive)
            return null;

        // Looks one year ahead: enough for any frequency.
        var from = today.AddMonths(-1);
        var to = today.AddYears(1).AddDays(1);
        var occurrences = RecurrenceCalculator.GetOccurrences(template.StartDate, template.Frequency, template.EndDate, from, to);
        if (occurrences.Count == 0)
            return null;

        var confirmed = (await _expenses.GetOccurrencesAsync(from, to)).Where(e => e.RecurringExpenseId == template.Id).Select(e => e.OccurrenceDate);
        var skipped = (await _templates.GetSkippedAsync(from, to)).Where(s => s.RecurringExpenseId == template.Id).Select(s => (DateOnly?)s.OccurrenceDate);
        var handled = confirmed.Concat(skipped).ToHashSet();

        return occurrences.Where(d => !handled.Contains(d)).Cast<DateOnly?>().FirstOrDefault();
    }

    private async Task ValidateAsync(RecurringExpenseInput input, int? previousCategoryId)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException("El nombre es obligatorio.");
        if (input.Amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (!Enum.IsDefined(input.Currency) || !Enum.IsDefined(input.Frequency))
            throw new ArgumentException("La moneda o la frecuencia no son válidas.");
        if (input.EndDate is not null && input.EndDate < input.StartDate)
            throw new ArgumentException("La fecha de fin no puede ser anterior a la de inicio.");

        var category = await _categories.GetByIdAsync(input.CategoryId) ?? throw new InvalidOperationException("La categoría no existe.");
        if (!category.IsActive && input.CategoryId != previousCategoryId)
            throw new InvalidOperationException("La categoría está inactiva.");

        if (input.DefaultPaymentMethod == PaymentMethod.CreditCard)
            throw new InvalidOperationException("Las tarjetas de crédito aún no están disponibles.");

        var hasOrigin = input.DefaultPaymentMethod is PaymentMethod.BankAccount or PaymentMethod.Cash && input.DefaultAccountId is not null;
        if (input.AutoConfirm && !hasOrigin)
            throw new InvalidOperationException("Para confirmarlo automáticamente elige con qué se paga.");

        if (hasOrigin)
        {
            var account = await _accounts.GetByIdAsync(input.DefaultAccountId!.Value) ?? throw new InvalidOperationException("La cuenta no existe.");
            var expected = input.DefaultPaymentMethod == PaymentMethod.Cash ? AccountType.Cash : AccountType.Bank;
            if (account.AccountType != expected)
                throw new InvalidOperationException($"«{account.Name}» no coincide con la forma de pago elegida.");
        }
    }

    private static void Apply(RecurringExpense entity, RecurringExpenseInput input)
    {
        entity.Name = input.Name.Trim();
        entity.Amount = input.Amount;
        entity.Currency = input.Currency;
        entity.Frequency = input.Frequency;
        entity.StartDate = input.StartDate;
        entity.EndDate = input.EndDate;
        entity.CategoryId = input.CategoryId;
        entity.AutoConfirm = input.AutoConfirm;
        entity.IsActive = input.IsActive;

        var hasOrigin = input.DefaultPaymentMethod is PaymentMethod.BankAccount or PaymentMethod.Cash && input.DefaultAccountId is not null;
        entity.DefaultPaymentMethod = hasOrigin ? input.DefaultPaymentMethod : PaymentMethod.Unspecified;
        entity.DefaultAccountId = hasOrigin ? input.DefaultAccountId : null;
    }

    private static RecurringExpenseDto ToDto(RecurringExpense t, DateOnly? next) => new()
    {
        Id = t.Id,
        Name = t.Name,
        Amount = t.Amount,
        Currency = t.Currency,
        Frequency = t.Frequency,
        StartDate = t.StartDate,
        EndDate = t.EndDate,
        CategoryId = t.CategoryId,
        DefaultPaymentMethod = t.DefaultPaymentMethod,
        DefaultAccountId = t.DefaultAccountId,
        AutoConfirm = t.AutoConfirm,
        IsActive = t.IsActive,
        NextDate = next
    };
}
