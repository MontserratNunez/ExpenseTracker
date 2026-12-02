using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Application.Interfaces;

public interface IExpenseRepository : IRepository<Expense>
{
    /// <summary>Real expenses with a date in [from, to], including their category.</summary>
    Task<List<Expense>> GetByRangeAsync(DateOnly from, DateOnly to);

    /// <summary>Expenses that confirm an occurrence of a recurring expense expected in [from, to], whatever date they were paid.</summary>
    Task<List<Expense>> GetOccurrencesAsync(DateOnly from, DateOnly to);
}

public interface IRecurringExpenseRepository : IRepository<RecurringExpense>
{
    /// <summary>Active templates that may occur within [from, to], including their category.</summary>
    Task<List<RecurringExpense>> GetActiveAsync(DateOnly from, DateOnly to);

    /// <summary>Occurrences of recurring expenses the user skipped, expected in [from, to].</summary>
    Task<List<SkippedOccurrence>> GetSkippedAsync(DateOnly from, DateOnly to);
}
