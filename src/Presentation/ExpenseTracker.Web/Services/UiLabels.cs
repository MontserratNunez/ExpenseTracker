using System.Globalization;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Web.Services;

/// <summary>Spanish labels for enums and months shown in the UI.</summary>
public static class UiLabels
{
    private static readonly CultureInfo Culture = CreateCulture();

    public static string InterestFrequencyName(InterestPaymentFrequency frequency) => frequency switch
    {
        InterestPaymentFrequency.Monthly => "Mensual",
        InterestPaymentFrequency.Quarterly => "Trimestral",
        InterestPaymentFrequency.SemiAnnual => "Semestral",
        _ => "Al vencimiento"
    };

    public static string CertificateStatusName(CertificateStatus status) => status switch
    {
        CertificateStatus.Active => "Activo",
        CertificateStatus.Matured => "Vencido",
        CertificateStatus.Renewed => "Renovado",
        CertificateStatus.Liquidated => "Liquidado",
        _ => "Cancelado antes"
    };

    public static ExpenseTracker.Web.Components.UI.Badge.BadgeTone CertificateTone(CertificateStatus status) => status switch
    {
        CertificateStatus.Active => ExpenseTracker.Web.Components.UI.Badge.BadgeTone.Blue,
        CertificateStatus.Matured => ExpenseTracker.Web.Components.UI.Badge.BadgeTone.Amber,
        CertificateStatus.CancelledEarly => ExpenseTracker.Web.Components.UI.Badge.BadgeTone.Red,
        _ => ExpenseTracker.Web.Components.UI.Badge.BadgeTone.Gray
    };

    public static string TermName(int months) => months % 12 == 0
        ? months == 12 ? "1 año" : $"{months / 12} años"
        : months == 1 ? "1 mes" : $"{months} meses";

    public static string FrequencyName(Frequency frequency) => frequency switch
    {
        Frequency.Weekly => "Semanal",
        Frequency.Biweekly => "Quincenal",
        Frequency.Monthly => "Mensual",
        Frequency.Quarterly => "Trimestral",
        Frequency.SemiAnnual => "Semestral",
        Frequency.Annual => "Anual",
        _ => frequency.ToString()
    };

    public static string DebtTypeName(DebtType type) => type switch
    {
        DebtType.Loan => "Préstamo",
        DebtType.Mortgage => "Hipoteca",
        _ => type.ToString()
    };

    public static string GoalPeriodName(GoalPeriod period) => period switch
    {
        GoalPeriod.Monthly => "Mensual",
        GoalPeriod.Annual => "Anual",
        GoalPeriod.Custom => "Personalizado",
        _ => period.ToString()
    };

    public static string GoalTrackingName(GoalTrackingMode mode) => mode switch
    {
        GoalTrackingMode.MonthlySavings => "Ahorro de cada mes",
        GoalTrackingMode.AccountBalance => "Saldo de cuentas de ahorro",
        _ => mode.ToString()
    };

    /// <summary>Month and year such as "mar 2029".</summary>
    public static string MonthYear(DateOnly date) => $"{ShortMonthName(date.Month).ToLower(Culture)} {date.Year}";

    /// <summary>Capitalized month name, e.g. "Noviembre".</summary>
    public static string MonthName(int month)
    {
        var name = Culture.DateTimeFormat.GetMonthName(month);
        return name.Length == 0 ? name : char.ToUpper(name[0], Culture) + name[1..];
    }

    /// <summary>Three-letter month name, e.g. "Nov".</summary>
    public static string ShortMonthName(int month) => MonthName(month)[..3];

    /// <summary>Short date such as "15 nov".</summary>
    public static string ShortDate(DateOnly date) => $"{date.Day} {ShortMonthName(date.Month).ToLower(Culture)}";

    /// <summary>Heading of a day group: "Hoy", "Ayer" or "lunes 16 nov".</summary>
    public static string DayHeading(DateOnly date, DateOnly today)
    {
        if (date == today)
            return "Hoy";
        if (date == today.AddDays(-1))
            return "Ayer";
        if (date == today.AddDays(1))
            return "Mañana";

        return $"{Culture.DateTimeFormat.GetDayName(date.DayOfWeek).ToLower(Culture)} {ShortDate(date)}";
    }

    private static CultureInfo CreateCulture()
    {
        try
        {
            return CultureInfo.GetCultureInfo("es-DO");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("es");
        }
    }
}
