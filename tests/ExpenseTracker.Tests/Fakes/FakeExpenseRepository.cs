using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Tests.Fakes;

public class FakeExpenseRepository : FakeRepository<Expense>, IExpenseRepository
{
    private readonly FakeRepository<Category> _categories;

    public FakeExpenseRepository(FakeRepository<Category> categories)
    {
        _categories = categories;
    }

    public Task<List<Expense>> GetByRangeAsync(DateOnly from, DateOnly to)
    {
        var result = Items
            .Where(e => e.Date >= from && e.Date <= to)
            .Select(WithCategory)
            .ToList();
        return Task.FromResult(result);
    }

    public Task<List<Expense>> GetOccurrencesAsync(DateOnly from, DateOnly to)
    {
        var result = Items
            .Where(e => e.RecurringExpenseId != null && e.OccurrenceDate >= from && e.OccurrenceDate <= to)
            .ToList();
        return Task.FromResult(result);
    }

    // The real repository includes the category; mimic it here.
    private Expense WithCategory(Expense e)
    {
        e.Category = _categories.Items.FirstOrDefault(c => c.Id == e.CategoryId);
        return e;
    }
}

public class FakeRecurringExpenseRepository : FakeRepository<RecurringExpense>, IRecurringExpenseRepository
{
    private readonly FakeRepository<Category> _categories;
    private readonly FakeRepository<SkippedOccurrence> _skipped;

    public FakeRecurringExpenseRepository(FakeRepository<Category> categories, FakeRepository<SkippedOccurrence> skipped)
    {
        _categories = categories;
        _skipped = skipped;
    }

    public Task<List<RecurringExpense>> GetActiveAsync(DateOnly from, DateOnly to)
    {
        var result = Items
            .Where(t => t.IsActive && t.StartDate <= to && (t.EndDate == null || t.EndDate >= from))
            .Select(t =>
            {
                t.Category = _categories.Items.FirstOrDefault(c => c.Id == t.CategoryId);
                return t;
            })
            .ToList();
        return Task.FromResult(result);
    }

    public Task<List<SkippedOccurrence>> GetSkippedAsync(DateOnly from, DateOnly to)
        => Task.FromResult(_skipped.Items
            .Where(s => s.RecurringExpenseId != null && s.OccurrenceDate >= from && s.OccurrenceDate <= to)
            .ToList());
}

/// <summary>A cash account that exists before the tests start, like the one every user is given.</summary>
public static class FakeAccounts
{
    public const int CashId = 1;

    public static FakeRepository<Account> WithCash()
    {
        var accounts = new FakeRepository<Account>();
        _ = accounts.AddAsync(new Account
        {
            Name = "Efectivo",
            AccountType = AccountType.Cash,
            Purpose = AccountPurpose.Operating,
            Currency = Currency.DOP,
            OpeningDate = new DateOnly(2000, 1, 1)
        });
        return accounts;
    }
}
