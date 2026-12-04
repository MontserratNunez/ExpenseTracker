using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Helpers;
using ExpenseTracker.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ExpenseTracker.Infrastructure.Persistence.Repositories;

/// <summary>Reference data changes rarely: it is kept in memory for 15 minutes.</summary>
public class PayrollReferenceProvider : IPayrollReferenceProvider
{
    private const string CacheKey = "payroll-reference";

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly IMemoryCache _cache;

    public PayrollReferenceProvider(IDbContextFactory<AppDbContext> factory, IMemoryCache cache)
    {
        _factory = factory;
        _cache = cache;
    }

    public async Task<PayrollTables> LoadAsync()
    {
        if (_cache.TryGetValue(CacheKey, out PayrollTables? cached))
            return cached!;

        await using var context = await _factory.CreateDbContextAsync();
        var tables = new PayrollTables(
            await context.Set<PayrollDeductionRate>().AsNoTracking().ToListAsync(),
            await context.Set<IncomeTaxBracket>().AsNoTracking().ToListAsync());
        return _cache.Set(CacheKey, tables, TimeSpan.FromMinutes(15));
    }
}
