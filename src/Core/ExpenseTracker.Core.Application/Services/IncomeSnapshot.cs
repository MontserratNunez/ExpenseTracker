using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Sources and rates loaded once. Every answer uses the revision in force in the month asked and the
/// rate of the date, never "the current amount".
/// </summary>
public class IncomeSnapshot
{
    private readonly CurrencyConverter _converter;

    private readonly PayrollTables _payroll;

    public IncomeSnapshot(List<IncomeSource> sources, CurrencyConverter converter, PayrollTables? payroll = null)
    {
        _payroll = payroll ?? PayrollTables.Empty;
        Sources = sources.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _converter = converter;
    }

    /// <summary>Every source, ordered by name.</summary>
    public List<IncomeSource> Sources { get; }

    public IncomeSourceRevision? Revision(int sourceId, int year, int month)
    {
        var source = Sources.FirstOrDefault(s => s.Id == sourceId);
        return source is not null && source.HasIncomeIn(year, month)
            ? source.GetRevision(new DateOnly(year, month, 1))
            : null;
    }

    /// <summary>
    /// Monthly equivalent of one source, or of all of them (null), in the base currency with the rate
    /// of day 1. A source without income that month counts 0.
    /// </summary>
    public decimal MonthlyBase(int? sourceId, int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return Sources
            .Where(s => (sourceId is null || s.Id == sourceId) && s.HasIncomeIn(year, month))
            .Sum(s =>
            {
                var revision = s.GetRevision(first)!;
                return IncomeSchedule.ToMonthlyAmount(
                    _converter.ToBase(MonthlyNet(revision, first), revision.Currency, first), revision.Frequency);
            });
    }

    /// <summary>Recurring income dates inside [from, to].</summary>
    public List<IncomeOccurrenceDto> Occurrences(DateOnly from, DateOnly to)
    {
        var result = new List<IncomeOccurrenceDto>();
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
        {
            var monthEnd = month.AddMonths(1).AddDays(-1);
            var start = from > month ? from : month;
            var end = to < monthEnd ? to : monthEnd;

            foreach (var source in Sources.Where(s => s.IsActive))
            {
                var revision = source.GetRevision(month);
                if (revision is null)
                    continue;

                foreach (var date in IncomeSchedule.GetOccurrences(source.StartDate, revision.Frequency, source.EndDate, start, end,
                    revision.FirstPayDay, revision.SecondPayDay))
                {
                    var net = Net(revision, month);
                    result.Add(new IncomeOccurrenceDto
                    {
                        SourceId = source.Id,
                        Name = source.Name,
                        Date = date,
                        Amount = net,
                        Currency = revision.Currency,
                        AmountInBase = _converter.ToBase(net, revision.Currency, date),
                        Deductions = PerPayment(revision, month)
                    });
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Deductions of a revision in a month, over its monthly gross in DOP. Null when nothing is withheld.
    /// </summary>
    public PayrollDeductionResult? Payroll(IncomeSourceRevision revision, DateOnly month)
    {
        if (!revision.AppliesSocialSecurity && !revision.AppliesIncomeTax && revision.OtherDeductionsMonthly == 0)
            return null;

        var gross = IncomeSchedule.ToMonthlyAmount(revision.Amount, revision.Frequency);
        if (revision.Currency != Currency.DOP)
            gross = Math.Round(_converter.ToBase(gross, revision.Currency, month) / _converter.ToBase(1m, Currency.DOP, month), 2, MidpointRounding.AwayFromZero);

        return PayrollDeductionCalculator.Calculate(
            gross, revision.AppliesSocialSecurity, revision.AppliesIncomeTax, revision.OtherDeductionsMonthly, _payroll, month);
    }

    /// <summary>The share of the monthly figures that belongs to one payment, in the currency of the revision.</summary>
    private IncomeDeductionsInput? PerPayment(IncomeSourceRevision revision, DateOnly month)
    {
        var payment = IncomeSchedule.PaymentAmount(revision.Amount, revision.Frequency);
        if (Payroll(revision, month) is not { GrossMonthly: > 0 } payroll)
            return null;

        decimal Share(decimal value) => Math.Round(payment * value / payroll.GrossMonthly, 2, MidpointRounding.AwayFromZero);
        var parts = new IncomeDeductionsInput
        {
            Gross = payment, Sfs = Share(payroll.Sfs), Afp = Share(payroll.Afp), Isr = Share(payroll.Isr)
        };
        // The rest goes here so the parts add up to the net exactly.
        parts.Other = payment - parts.Sfs - parts.Afp - parts.Isr - Share(payroll.NetMonthly);
        return parts;
    }

    private decimal Net(IncomeSourceRevision revision, DateOnly month)
        => PerPayment(revision, month)?.Net ?? IncomeSchedule.PaymentAmount(revision.Amount, revision.Frequency);

    /// <summary>What one frequency period brings: for a quincenal income, the two payments of the month.</summary>
    private decimal MonthlyNet(IncomeSourceRevision revision, DateOnly month)
        => revision.Frequency == Frequency.Biweekly ? Net(revision, month) * 2m : Net(revision, month);

    public IncomeBasesDto Bases(int year, int month) => new()
    {
        Sources = Sources.Select(s => new IncomeBaseDto
        {
            SourceId = s.Id,
            Name = s.Name,
            MonthlyAmount = MonthlyBase(s.Id, year, month),
            HasIncome = s.HasIncomeIn(year, month)
        }).ToList(),
        RecurringTotal = MonthlyBase(null, year, month)
    };
}
