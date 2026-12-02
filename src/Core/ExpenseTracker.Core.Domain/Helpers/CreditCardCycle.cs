namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>
/// The dates of the billing cycle of a card. The cycle closes on the statement day; what is bought after it
/// goes in the next statement. A day that does not exist in a month (the 31st) becomes the last day of it.
/// </summary>
public static class CreditCardCycle
{
    public static DateOnly InMonth(int year, int month, int day)
        => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));

    /// <summary>The statement date of the month of <paramref name="date"/>.</summary>
    public static DateOnly StatementOfMonth(DateOnly date, int statementDay)
        => InMonth(date.Year, date.Month, statementDay);

    /// <summary>The last statement date that is not after <paramref name="date"/>.</summary>
    public static DateOnly LastStatementOnOrBefore(DateOnly date, int statementDay)
    {
        var inMonth = StatementOfMonth(date, statementDay);
        return inMonth <= date ? inMonth : Previous(inMonth, statementDay);
    }

    /// <summary>The first statement date that is not before <paramref name="date"/>: the statement a purchase of that day goes in.</summary>
    public static DateOnly StatementOnOrAfter(DateOnly date, int statementDay)
    {
        var inMonth = StatementOfMonth(date, statementDay);
        return inMonth >= date ? inMonth : Next(inMonth, statementDay);
    }

    public static DateOnly Next(DateOnly statement, int statementDay)
    {
        var month = statement.AddMonths(1);
        return InMonth(month.Year, month.Month, statementDay);
    }

    public static DateOnly Previous(DateOnly statement, int statementDay)
    {
        var month = statement.AddMonths(-1);
        return InMonth(month.Year, month.Month, statementDay);
    }

    /// <summary>The last day to pay the statement: in its own month when the due day comes after the statement day, else in the next.</summary>
    public static DateOnly DueDate(DateOnly statement, int statementDay, int dueDay)
    {
        var month = dueDay > statementDay ? statement : statement.AddMonths(1);
        return InMonth(month.Year, month.Month, dueDay);
    }
}
