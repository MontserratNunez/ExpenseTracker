using System.Globalization;
using System.Text;

namespace ExpenseTracker.Core.Application.Helpers;

/// <summary>CSV with comma separator and dot decimals, safe to open in a spreadsheet.</summary>
public static class CsvBuilder
{
    public static string Build(IEnumerable<string> headers, IEnumerable<object?[]> rows)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(",", headers.Select(h => Cell(h)))).Append("\r\n");
        foreach (var row in rows)
            csv.Append(string.Join(",", row.Select(Cell))).Append("\r\n");
        return csv.ToString();
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            decimal number => number.ToString("0.####", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };

        // A text that starts like a formula would be executed by the spreadsheet.
        if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0]))
            text = "'" + text;

        return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
