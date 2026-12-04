using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>
/// The rates and scales loaded once. A month uses the newest one dated on or before its day 1; a month older than all
/// of them uses the oldest, and says so.
/// </summary>
public class PayrollTables
{
    public PayrollTables(List<PayrollDeductionRate> rates, List<IncomeTaxBracket> brackets)
    {
        Rates = rates;
        Brackets = brackets;
    }

    public static PayrollTables Empty => new(new(), new());

    public List<PayrollDeductionRate> Rates { get; }
    public List<IncomeTaxBracket> Brackets { get; }

    public PayrollDeductionRate? RateFor(PayrollDeductionCode code, DateOnly month)
    {
        var rates = Rates.Where(r => r.Code == code).ToList();
        return rates.Where(r => r.EffectiveFrom <= month).MaxBy(r => r.EffectiveFrom) ?? rates.MinBy(r => r.EffectiveFrom);
    }

    public List<IncomeTaxBracket> ScaleFor(DateOnly month)
    {
        if (Brackets.Count == 0)
            return new();

        var inForce = Brackets.Where(b => b.EffectiveFrom <= month).ToList();
        var date = inForce.Count > 0 ? inForce.Max(b => b.EffectiveFrom) : Brackets.Min(b => b.EffectiveFrom);
        return Brackets.Where(b => b.EffectiveFrom == date).OrderBy(b => b.Order).ToList();
    }

    /// <summary>Dates on which something changes after a month.</summary>
    public List<DateOnly> ChangesAfter(DateOnly month)
        => Rates.Select(r => r.EffectiveFrom).Concat(Brackets.Select(b => b.EffectiveFrom))
            .Where(d => d > month).Distinct().OrderBy(d => d).ToList();
}
