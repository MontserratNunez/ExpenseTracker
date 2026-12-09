using ExpenseTracker.Core.Domain.Entities;

namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>The withholding rates and bank holidays loaded from the reference schema.</summary>
public class CertificateTables
{
    private readonly List<InterestWithholdingRate> _rates;
    private readonly HashSet<DateOnly> _holidays;

    public CertificateTables(IEnumerable<InterestWithholdingRate> rates, IEnumerable<BankHoliday> holidays)
    {
        _rates = rates.OrderBy(r => r.EffectiveFrom).ToList();
        _holidays = holidays.Select(h => h.Date).ToHashSet();
    }

    /// <summary>The one in force on a date; the oldest for dates before it.</summary>
    public decimal WithholdingOn(DateOnly date)
        => (_rates.LastOrDefault(r => r.EffectiveFrom <= date) ?? _rates.FirstOrDefault())?.Rate
           ?? throw new InvalidOperationException("No hay una tasa de retención de intereses registrada.");

    public DateOnly NextBusinessDay(DateOnly date)
    {
        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || _holidays.Contains(date))
            date = date.AddDays(1);
        return date;
    }
}
