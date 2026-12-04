using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>
/// How a recurring income is paid. It differs from expenses in one case: a "quincenal" income states the amount of
/// the whole month and is paid in two halves, on two days the user chooses (15 and 30 by default). A day the month does not have becomes its last one.
/// </summary>
public static class IncomeSchedule
{
    public const int DefaultFirstPayDay = 15;
    public const int DefaultSecondPayDay = 30;

    public static List<DateOnly> GetOccurrences(
        DateOnly start, Frequency frequency, DateOnly? end, DateOnly from, DateOnly to,
        int firstPayDay = DefaultFirstPayDay, int secondPayDay = DefaultSecondPayDay)
    {
        if (frequency != Frequency.Biweekly)
            return RecurrenceCalculator.GetOccurrences(start, frequency, end, from, to);

        var result = new List<DateOnly>();
        var first = from > start ? from : start;
        var last = end.HasValue && end.Value < to ? end.Value : to;

        for (var month = new DateOnly(first.Year, first.Month, 1); month <= last; month = month.AddMonths(1))
        {
            var length = DateTime.DaysInMonth(month.Year, month.Month);
            foreach (var day in new[] { Math.Min(firstPayDay, length), Math.Min(secondPayDay, length) })
            {
                var date = new DateOnly(month.Year, month.Month, day);
                if (date >= first && date <= last)
                    result.Add(date);
            }
        }

        return result;
    }

    /// <summary>What one payment is of the amount of the source.</summary>
    public static decimal PaymentAmount(decimal amount, Frequency frequency)
        => frequency == Frequency.Biweekly ? Math.Round(amount / 2m, 2, MidpointRounding.AwayFromZero) : amount;

    public static decimal ToMonthlyAmount(decimal amount, Frequency frequency)
        => frequency == Frequency.Biweekly ? amount : RecurrenceCalculator.ToMonthlyAmount(amount, frequency);
}
