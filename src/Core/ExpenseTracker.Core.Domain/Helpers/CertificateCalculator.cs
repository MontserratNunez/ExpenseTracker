using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Domain.Helpers;

/// <summary>The interest of one period.</summary>
public class CertificatePeriod
{
    public DateOnly PeriodStart { get; set; }
    public DateOnly PaymentDate { get; set; }
    public int Days { get; set; }
    public decimal PrincipalBase { get; set; }
    public decimal AppliedRate { get; set; }
    public decimal Gross { get; set; }
    public decimal WithholdingRate { get; set; }
    public decimal Withholding { get; set; }
    public decimal Net => Gross - Withholding;
    public decimal NewPrincipal { get; set; }
}

public static class CertificateCalculator
{
    public static int BaseDays(DayCountBasis basis) => basis == DayCountBasis.Actual365 ? 365 : 360;

    public static DateOnly SuggestedMaturity(DateOnly opening, int termMonths, bool adjust, CertificateTables tables)
    {
        var nominal = opening.AddMonths(termMonths);
        return adjust ? tables.NextBusinessDay(nominal) : nominal;
    }

    /// <summary>
    /// Payment dates of a term. The nominal dates always start from the opening (not from the previous adjusted one)
    /// and the last payment is the maturity.
    /// </summary>
    public static List<DateOnly> PaymentDates(Certificate certificate, CertificateTables tables)
    {
        var dates = new List<DateOnly>();
        if (certificate.PaymentFrequency != InterestPaymentFrequency.AtMaturity)
        {
            var step = (int)certificate.PaymentFrequency;
            for (var k = 1; ; k++)
            {
                var date = certificate.OpeningDate.AddMonths(k * step);
                if (certificate.AdjustToBusinessDay)
                    date = tables.NextBusinessDay(date);
                if (date >= certificate.MaturityDate)
                    break;
                dates.Add(date);
            }
        }

        dates.Add(certificate.MaturityDate);
        return dates;
    }

    /// <summary>The rate in force on a date, in percent.</summary>
    public static decimal RateOn(Certificate certificate, DateOnly date)
    {
        var ordered = certificate.Rates.OrderBy(r => r.EffectiveFrom).ToList();
        return (ordered.LastOrDefault(r => r.EffectiveFrom <= date) ?? ordered.First()).AnnualRate;
    }

    /// <summary>Actual days over 360 or 365, by stretches when the rate changed; rounded once.</summary>
    public static CertificatePeriod Period(
        Certificate certificate, decimal principal, DateOnly start, DateOnly end, CertificateTables tables)
    {
        var cuts = certificate.Rates
            .Select(r => r.EffectiveFrom)
            .Where(d => d > start && d < end)
            .Append(start)
            .Append(end)
            .Distinct()
            .Order()
            .ToList();

        decimal rateDays = 0m;
        for (var i = 0; i < cuts.Count - 1; i++)
            rateDays += RateOn(certificate, cuts[i]) * (cuts[i + 1].DayNumber - cuts[i].DayNumber);

        var days = end.DayNumber - start.DayNumber;
        var gross = Round(principal * rateDays / 100m / BaseDays(certificate.DayCountBasis));
        var withholdingRate = certificate.WithholdingApplies ? tables.WithholdingOn(end) : 0m;
        var period = new CertificatePeriod
        {
            PeriodStart = start,
            PaymentDate = end,
            Days = days,
            PrincipalBase = principal,
            AppliedRate = days == 0 ? 0m : Math.Round(rateDays / days, 4),
            Gross = gross,
            WithholdingRate = withholdingRate,
            Withholding = Round(gross * withholdingRate)
        };
        period.NewPrincipal = certificate.PayoutMode == InterestPayoutMode.Reinvest ? principal + period.Net : principal;
        return period;
    }

    /// <summary>The balance that earns interest after what is already registered.</summary>
    public static decimal CurrentPrincipal(Certificate certificate)
        => certificate.StartPrincipal
           + certificate.Payments.Where(p => p.PayoutMode == InterestPayoutMode.Reinvest).Sum(p => p.NetInterest);

    public static DateOnly LastCut(Certificate certificate)
        => certificate.Payments.Count == 0 ? certificate.StartDate : certificate.Payments.Max(p => p.PaymentDate);

    /// <summary>The periods that are not registered yet, up to the maturity.</summary>
    public static List<CertificatePeriod> Project(Certificate certificate, CertificateTables tables)
    {
        var result = new List<CertificatePeriod>();
        var start = LastCut(certificate);
        var principal = CurrentPrincipal(certificate);
        foreach (var date in PaymentDates(certificate, tables).Where(d => d > start))
        {
            var period = Period(certificate, principal, start, date, tables);
            result.Add(period);
            principal = period.NewPrincipal;
            start = date;
        }

        return result;
    }

    /// <summary>Interest generated since the last payment up to a day (never past the maturity).</summary>
    public static CertificatePeriod Accrued(Certificate certificate, DateOnly today, CertificateTables tables)
    {
        var start = LastCut(certificate);
        var end = today < certificate.MaturityDate ? today : certificate.MaturityDate;
        if (end < start)
            end = start;
        return Period(certificate, CurrentPrincipal(certificate), start, end, tables);
    }

    /// <summary>The effective annual rate as the bank defines it: the nominal one after the withholding, in percent.</summary>
    public static decimal EffectiveRate(decimal annualRate, bool withholdingApplies, decimal withholdingRate)
        => Round(annualRate * (1m - (withholdingApplies ? withholdingRate : 0m)));

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
