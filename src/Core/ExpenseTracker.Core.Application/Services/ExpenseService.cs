using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>Real expenses. The expected ones (occurrences of a recurring expense) live in <see cref="RecurringExpenseService"/>.</summary>
public class ExpenseService
{
    private readonly IExpenseRepository _expenses;
    private readonly IRepository<Category> _categories;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<CreditCard> _cards;
    private readonly IRepository<CreditCardBalance> _cardBalances;
    private readonly IRecurringExpenseRepository _recurring;
    private readonly CurrencyService _currency;
    private readonly MonthlyLedgerService _ledger;
    private readonly IDateProvider _dateProvider;

    public ExpenseService(
        IExpenseRepository expenses,
        IRepository<Category> categories,
        IRepository<Account> accounts,
        IRepository<CreditCard> cards,
        IRepository<CreditCardBalance> cardBalances,
        IRecurringExpenseRepository recurring,
        CurrencyService currency,
        MonthlyLedgerService ledger,
        IDateProvider dateProvider)
    {
        _expenses = expenses;
        _categories = categories;
        _accounts = accounts;
        _cards = cards;
        _cardBalances = cardBalances;
        _recurring = recurring;
        _currency = currency;
        _ledger = ledger;
        _dateProvider = dateProvider;
    }

    public async Task<ExpenseDto?> GetByIdAsync(int id)
    {
        var expense = await _expenses.GetByIdAsync(id);
        return expense is null ? null : ToDto(expense);
    }

    public async Task<ExpenseDto> CreateAsync(ExpenseInput input)
    {
        Validate(input);
        await EnsureCategoryAsync(input.CategoryId, previousCategoryId: null);

        var entity = new Expense();
        await ApplyAsync(entity, input);
        await ApplyLinkAsync(entity, input);
        await _expenses.AddAsync(entity);
        return ToDto(entity);
    }

    /// <summary>The link to an occurrence is not changed by editing: it is whatever the expense confirmed.</summary>
    public async Task<ExpenseDto> UpdateAsync(int id, ExpenseInput input)
    {
        Validate(input);

        var entity = await GetOrThrowAsync(id);
        await EnsureCategoryAsync(input.CategoryId, previousCategoryId: entity.CategoryId);

        await ApplyAsync(entity, input);
        await _expenses.UpdateAsync(entity);
        return ToDto(entity);
    }

    /// <summary>Deletes the expense. When it confirmed an occurrence, that occurrence is expected again.</summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await GetOrThrowAsync(id);
        await _expenses.DeleteAsync(entity);
    }

    /// <summary>
    /// Brings back an expense that was just deleted (the Undo of a delete). It is created again with the same values,
    /// keeping the amounts it had, and gets a new id.
    /// </summary>
    public async Task<ExpenseDto> RestoreAsync(ExpenseDto deleted)
    {
        // The expense already had this category, so an inactive one is accepted, as when editing.
        await EnsureCategoryAsync(deleted.CategoryId, previousCategoryId: deleted.CategoryId);

        var entity = new Expense
        {
            Name = deleted.Name,
            Amount = deleted.Amount,
            Currency = deleted.Currency,
            AmountInBase = deleted.AmountInBase,
            ExchangeRateUsed = deleted.ExchangeRateUsed,
            Date = deleted.Date,
            CategoryId = deleted.CategoryId,
            PaymentMethod = deleted.PaymentMethod,
            AccountId = deleted.AccountId,
            CreditCardBalanceId = deleted.CreditCardBalanceId,
            ChargedAmount = deleted.ChargedAmount,
            IsExtraordinary = deleted.IsExtraordinary,
            IsRefund = deleted.IsRefund,
            Notes = deleted.Notes
        };

        // Its occurrence is only linked again if the template is still there and the occurrence still free.
        if (deleted.RecurringExpenseId is { } templateId && deleted.OccurrenceDate is { } occurrence
            && await _recurring.GetByIdAsync(templateId) is not null
            && (await _expenses.GetOccurrencesAsync(occurrence, occurrence)).All(e => e.RecurringExpenseId != templateId))
        {
            entity.RecurringExpenseId = templateId;
            entity.OccurrenceDate = occurrence;
        }

        await _expenses.AddAsync(entity);
        return ToDto(entity);
    }

    public async Task<MonthExpensesDto> GetMonthAsync(int year, int month)
    {
        var items = await _ledger.GetMonthAsync(year, month);

        var result = new MonthExpensesDto
        {
            Year = year,
            Month = month,
            Items = items,
            TotalSpent = items.Where(i => i.Status == LedgerStatus.Spent).Sum(i => i.AmountInBase),
            TotalPending = items.Where(i => i.Status == LedgerStatus.Pending).Sum(i => i.AmountInBase)
        };

        result.ByCategory = items
            .GroupBy(i => new { i.CategoryId, i.CategoryName, i.CategoryColor })
            .Select(g => new CategoryTotalDto
            {
                CategoryId = g.Key.CategoryId,
                CategoryName = g.Key.CategoryName,
                CategoryColor = g.Key.CategoryColor,
                Spent = g.Where(i => i.Status == LedgerStatus.Spent).Sum(i => i.AmountInBase),
                Pending = g.Where(i => i.Status == LedgerStatus.Pending).Sum(i => i.AmountInBase)
            })
            .OrderByDescending(c => c.Spent + c.Pending)
            .ToList();

        return result;
    }

    /// <summary>Total of each month of the year (spent plus pending, in base currency): 12 values, January first.</summary>
    public async Task<decimal[]> GetYearTotalsAsync(int year)
    {
        if (year < 1 || year > 9999)
            throw new ArgumentException("El año no es válido.");

        var totals = new decimal[12];
        for (var month = 1; month <= 12; month++)
        {
            var items = await _ledger.GetMonthAsync(year, month);
            totals[month - 1] = items.Sum(i => i.AmountInBase);
        }

        return totals;
    }

    /// <summary>
    /// Finds expenses by name (any case, any part of it) among the last 12 months, plus the active recurring ones.
    /// Newest first, at most <paramref name="max"/>. Used by the command palette.
    /// </summary>
    public async Task<List<ExpenseSearchResult>> SearchAsync(string text, int max = 8)
    {
        var key = (text ?? string.Empty).Trim().ToLower();
        if (key.Length == 0 || max <= 0)
            return new List<ExpenseSearchResult>();

        var today = _dateProvider.Today;
        var from = today.AddMonths(-12);
        var categories = (await _categories.ListAsync()).ToDictionary(c => c.Id, c => c.Name);

        var real = (await _expenses.ListAsync(e => e.Name.ToLower().Contains(key) && e.Date >= from))
            .Select(e => new ExpenseSearchResult
            {
                Id = e.Id,
                Name = e.Name,
                CategoryName = categories.GetValueOrDefault(e.CategoryId, string.Empty),
                Amount = e.Amount,
                Currency = e.Currency,
                Date = e.Date,
                IsRecurring = false,
                MonthToShow = e.Date
            });

        var templates = (await _recurring.ListAsync(t => t.Name.ToLower().Contains(key) && t.IsActive && (t.EndDate == null || t.EndDate >= today)))
            .Select(t => new ExpenseSearchResult
            {
                Id = t.Id,
                Name = t.Name,
                CategoryName = categories.GetValueOrDefault(t.CategoryId, string.Empty),
                Amount = t.Amount,
                Currency = t.Currency,
                Date = t.StartDate,
                IsRecurring = true,
                MonthToShow = today
            });

        return real.Concat(templates)
            .OrderBy(e => e.Name.ToLower().StartsWith(key) ? 0 : 1)
            .ThenByDescending(e => e.Date)
            .ThenByDescending(e => e.Id)
            .Take(max)
            .ToList();
    }

    /// <summary>The category used the last time an expense had this name (any case), or null. Used to prefill the quick-add.</summary>
    public async Task<int?> GetLastCategoryIdAsync(string name)
        => (await LastWithNameAsync(name))?.CategoryId;

    /// <summary>What it was paid with the last time an expense had this name (any case), or null.</summary>
    public async Task<(PaymentMethod Method, int? AccountId)?> GetLastOriginAsync(string name)
    {
        var last = await LastWithNameAsync(name);
        return last is { PaymentMethod: PaymentMethod.BankAccount or PaymentMethod.Cash }
            ? (last.PaymentMethod, last.AccountId)
            : null;
    }

    // ---------- Helpers ----------

    private async Task<Expense?> LastWithNameAsync(string name)
    {
        var key = (name ?? string.Empty).Trim().ToLower();
        if (key.Length == 0)
            return null;

        var matches = await _expenses.ListAsync(e => e.Name.ToLower() == key);
        return matches.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id).FirstOrDefault();
    }

    private async Task<Expense> GetOrThrowAsync(int id)
        => await _expenses.GetByIdAsync(id) ?? throw new InvalidOperationException("El gasto no existe.");

    private async Task EnsureCategoryAsync(int categoryId, int? previousCategoryId)
    {
        var category = await _categories.GetByIdAsync(categoryId)
            ?? throw new InvalidOperationException("La categoría no existe.");

        // An expense may keep an inactive category it already had, but new choices must be active.
        if (!category.IsActive && categoryId != previousCategoryId)
            throw new InvalidOperationException("La categoría está inactiva.");
    }

    private static void Validate(ExpenseInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException("El nombre es obligatorio.");
        if (input.Amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (!Enum.IsDefined(input.Currency))
            throw new ArgumentException("La moneda no es válida.");
        if (input.ChargedAmount is <= 0)
            throw new ArgumentException("El monto cobrado debe ser mayor que cero.");
    }

    private async Task ApplyAsync(Expense entity, ExpenseInput input)
    {
        var (account, cardBalance) = await ResolveOriginAsync(input);

        entity.Name = input.Name.Trim();
        entity.Amount = input.Amount;
        entity.Currency = input.Currency;
        entity.CategoryId = input.CategoryId;
        entity.Date = input.Date;
        entity.IsExtraordinary = input.IsExtraordinary;
        entity.IsRefund = input.IsRefund;
        entity.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();

        entity.AmountInBase = await _currency.ConvertToBaseAsync(input.Amount, input.Currency, input.Date);
        entity.ExchangeRateUsed = await _currency.GetRateAsync(input.Currency, input.Date);

        entity.PaymentMethod = input.PaymentMethod;
        entity.AccountId = account?.Id;
        entity.CreditCardBalanceId = cardBalance?.Id;
        entity.ChargedAmount = await ChargedAmountAsync((account?.Currency ?? cardBalance!.Currency), input, entity.AmountInBase);
    }

    /// <summary>The account the expense was paid from, which has to match the way of paying.</summary>
    private async Task<(Account? Account, CreditCardBalance? Balance)> ResolveOriginAsync(ExpenseInput input)
    {
        if (input.PaymentMethod == PaymentMethod.CreditCard)
            return (null, await ResolveCardAsync(input));
        if (input.PaymentMethod is not (PaymentMethod.BankAccount or PaymentMethod.Cash))
            throw new InvalidOperationException("Indica con qué pagaste: una cuenta o efectivo.");
        if (input.AccountId is not { } accountId)
            throw new InvalidOperationException(input.PaymentMethod == PaymentMethod.Cash ? "Elige el efectivo con el que pagaste." : "Elige la cuenta con la que pagaste.");

        var account = await _accounts.GetByIdAsync(accountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        var expectedType = input.PaymentMethod == PaymentMethod.Cash ? AccountType.Cash : AccountType.Bank;
        if (account.AccountType != expectedType)
            throw new InvalidOperationException(expectedType == AccountType.Cash
                ? $"«{account.Name}» no es efectivo."
                : $"«{account.Name}» no es una cuenta de banco.");
        if (!account.IsActive)
            throw new InvalidOperationException($"La cuenta «{account.Name}» está desactivada.");
        if (input.Date < account.OpeningDate)
            throw new InvalidOperationException($"La cuenta «{account.Name}» empieza el {account.OpeningDate:d}: no puede tener gastos anteriores.");

        return (account, null);
    }

    /// <summary>The card balance a purchase is charged to: its card has to be active and already exist on that date.</summary>
    private async Task<CreditCardBalance> ResolveCardAsync(ExpenseInput input)
    {
        if (input.CreditCardBalanceId is not { } balanceId)
            throw new InvalidOperationException("Elige la tarjeta con la que pagaste.");

        var balance = await _cardBalances.GetByIdAsync(balanceId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        var card = await _cards.GetByIdAsync(balance.CreditCardId) ?? throw new InvalidOperationException("La tarjeta no existe.");
        if (!card.IsActive)
            throw new InvalidOperationException($"La tarjeta «{card.Name}» está desactivada.");
        if (input.Date < balance.OpeningDate)
            throw new InvalidOperationException($"La tarjeta «{card.Name}» empieza el {balance.OpeningDate:d}: no puede tener compras anteriores.");

        return balance;
    }

    /// <summary>What the account was charged, only when its currency is not the one of the purchase (estimated when not given).</summary>
    private async Task<decimal?> ChargedAmountAsync(Currency chargedIn, ExpenseInput input, decimal amountInBase)
    {
        if (chargedIn == input.Currency)
            return null;
        if (input.ChargedAmount is { } given)
            return given;

        var rate = await _currency.GetRateAsync(chargedIn, input.Date);
        return Math.Round(amountInBase / rate, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Links the expense to the occurrence it confirms, if any, once.</summary>
    private async Task ApplyLinkAsync(Expense entity, ExpenseInput input)
    {
        if (input.RecurringExpenseId is not { } templateId)
            return;

        var template = await _recurring.GetByIdAsync(templateId)
            ?? throw new InvalidOperationException("El gasto recurrente no existe.");
        if (input.OccurrenceDate is not { } occurrence
            || RecurrenceCalculator.GetOccurrences(template.StartDate, template.Frequency, template.EndDate, occurrence, occurrence).Count == 0)
            throw new InvalidOperationException("Esa fecha no corresponde a una ocurrencia del gasto recurrente.");
        if ((await _expenses.GetOccurrencesAsync(occurrence, occurrence)).Any(e => e.RecurringExpenseId == templateId))
            throw new InvalidOperationException("Esa ocurrencia ya está confirmada.");

        entity.RecurringExpenseId = templateId;
        entity.OccurrenceDate = occurrence;
    }

    private static ExpenseDto ToDto(Expense e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        Amount = e.Amount,
        Currency = e.Currency,
        AmountInBase = e.AmountInBase,
        ExchangeRateUsed = e.ExchangeRateUsed,
        Date = e.Date,
        CategoryId = e.CategoryId,
        PaymentMethod = e.PaymentMethod,
        AccountId = e.AccountId,
        CreditCardBalanceId = e.CreditCardBalanceId,
        ChargedAmount = e.ChargedAmount,
        RecurringExpenseId = e.RecurringExpenseId,
        OccurrenceDate = e.OccurrenceDate,
        IsExtraordinary = e.IsExtraordinary,
        IsRefund = e.IsRefund,
        Notes = e.Notes
    };
}
