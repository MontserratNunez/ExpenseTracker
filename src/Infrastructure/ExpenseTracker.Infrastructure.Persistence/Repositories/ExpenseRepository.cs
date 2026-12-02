using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Infrastructure.Persistence.Repositories;

public class ExpenseRepository : Repository<Expense>, IExpenseRepository
{
    public ExpenseRepository(IDbContextFactory<AppDbContext> factory) : base(factory)
    {
    }

    public async Task<List<Expense>> GetByRangeAsync(DateOnly from, DateOnly to)
    {
        await using var context = await Factory.CreateDbContextAsync();
        return await context.Expenses
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date)
            .ToListAsync();
    }

    public async Task<List<Expense>> GetOccurrencesAsync(DateOnly from, DateOnly to)
    {
        await using var context = await Factory.CreateDbContextAsync();
        return await context.Expenses
            .AsNoTracking()
            .Where(e => e.RecurringExpenseId != null && e.OccurrenceDate >= from && e.OccurrenceDate <= to)
            .ToListAsync();
    }
}

public class RecurringExpenseRepository : Repository<RecurringExpense>, IRecurringExpenseRepository
{
    public RecurringExpenseRepository(IDbContextFactory<AppDbContext> factory) : base(factory)
    {
    }

    public async Task<List<RecurringExpense>> GetActiveAsync(DateOnly from, DateOnly to)
    {
        await using var context = await Factory.CreateDbContextAsync();
        return await context.RecurringExpenses
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => e.IsActive && e.StartDate <= to && (e.EndDate == null || e.EndDate >= from))
            .ToListAsync();
    }

    public async Task<List<SkippedOccurrence>> GetSkippedAsync(DateOnly from, DateOnly to)
    {
        await using var context = await Factory.CreateDbContextAsync();
        return await context.SkippedOccurrences
            .AsNoTracking()
            .Where(s => s.RecurringExpenseId != null && s.OccurrenceDate >= from && s.OccurrenceDate <= to)
            .ToListAsync();
    }
}
