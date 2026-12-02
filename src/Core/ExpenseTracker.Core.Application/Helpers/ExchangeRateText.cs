using System.Globalization;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Helpers;

/// <summary>The rate implied by two amounts of different currencies, such as "1 USD = 61.00 DOP".</summary>
public static class ExchangeRateText
{
    /// <param name="baseCurrency">The foreign currency is read against it when one of the two is the base.</param>
    public static string Implied(Currency from, decimal amountFrom, Currency to, decimal amountTo, Currency baseCurrency)
    {
        if (amountFrom <= 0 || amountTo <= 0 || from == to)
            return string.Empty;

        // "1 foreign = N base" when the base is involved, otherwise "1 destination = N source".
        var foreignIsSource = from != baseCurrency && to == baseCurrency;
        var (foreign, rate, other) = foreignIsSource
            ? (from, amountTo / amountFrom, to)
            : (to, amountFrom / amountTo, from);

        return string.Create(CultureInfo.GetCultureInfo("es-DO"), $"1 {foreign} = {rate:0.00####} {other}");
    }
}
