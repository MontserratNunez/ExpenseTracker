using System.Globalization;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

public class IncomeService : IIncomeResolver
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    private readonly IIncomeSourceRepository _sources;
    private readonly IRepository<Income> _incomes;
    private readonly IBudgetPlanRepository _plans;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<SkippedOccurrence> _skipped;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;
    private readonly IPayrollReferenceProvider? _payroll;

    public IncomeService(
        IIncomeSourceRepository sources,
        IRepository<Income> incomes,
        IBudgetPlanRepository plans,
        IRepository<Account> accounts,
        IRepository<SkippedOccurrence> skipped,
        CurrencyService currency,
        IDateProvider dateProvider,
        IPayrollReferenceProvider? payroll = null)
    {
        _payroll = payroll;
        _sources = sources;
        _incomes = incomes;
        _plans = plans;
        _accounts = accounts;
        _skipped = skipped;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    private DateOnly CurrentMonth => FirstDay(_dateProvider.Today);

    // ---------- Recurring sources ----------

    public async Task<List<IncomeSourceDto>> ListSourcesAsync()
    {
        var items = await _sources.GetAllWithRevisionsAsync();
        var snapshot = await LoadSnapshotAsync();
        return items
            .OrderByDescending(s => s.IsActive)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => WithNet(ToDto(s), snapshot))
            .ToList();
    }

    public async Task<IncomeSourceDto> CreateSourceAsync(IncomeSourceInput input)
    {
        Validate(input);
        await EnsureDefaultAccountAsync(input);

        var entity = new IncomeSource();
        Apply(entity, input);
        entity.Revisions.Add(new IncomeSourceRevision
        {
            EffectiveFrom = FirstDay(input.StartDate),
            Amount = input.Amount,
            Currency = input.Currency,
            Frequency = input.Frequency,
            AppliesSocialSecurity = input.AppliesSocialSecurity,
            AppliesIncomeTax = input.AppliesIncomeTax,
            OtherDeductionsMonthly = input.OtherDeductionsMonthly,
            FirstPayDay = input.FirstPayDay, SecondPayDay = input.SecondPayDay
        });
        await _sources.SaveAsync(entity);
        return ToDto(entity);
    }

    /// <summary>
    /// A new amount, currency or frequency becomes a revision from <c>ChangeFrom</c> (this month or later).
    /// Name changes affect nothing. Start, end and "active" changes that reach past months need
    /// <c>ConfirmPastChanges</c>.
    /// </summary>
    public async Task<IncomeSourceDto> UpdateSourceAsync(int id, IncomeSourceInput input)
    {
        var (source, impact) = await PrepareUpdateAsync(id, input);
        if (impact.Warning is not null && !input.ConfirmPastChanges)
            throw new InvalidOperationException(impact.Warning);

        await _sources.SaveAsync(source);
        return ToDto(source);
    }

    /// <summary>Past months that saving this edit would change.</summary>
    public async Task<PastImpactDto> PreviewUpdateAsync(int id, IncomeSourceInput input)
        => (await PrepareUpdateAsync(id, input)).Impact;

    /// <summary>New values from this month or a later one. Earlier revisions are not touched.</summary>
    public async Task CreateRevisionAsync(int sourceId, IncomeRevisionInput input, DateOnly effectiveFrom)
    {
        var source = await FindAsync(sourceId);
        ValidateValues(input.Amount, input.Currency, input.Frequency);
        ValidatePayDays(input.Frequency, input.FirstPayDay, input.SecondPayDay);
        SetRevision(source, ChangeMonth(source.StartDate, effectiveFrom), ValuesOf(input));
        await _sources.SaveAsync(source);
    }

    /// <summary>Past months that a history correction would change.</summary>
    public async Task<PastImpactDto> PreviewCorrectionAsync(int sourceId, IncomeRevisionInput input)
        => (await PrepareCorrectionAsync(sourceId, input)).Impact;

    /// <summary>
    /// The only way to give past months other values: to record an earlier salary or fix a typo.
    /// Returns the months that changed.
    /// </summary>
    public async Task<PastImpactDto> CorrectHistoryAsync(int sourceId, IncomeRevisionInput input)
    {
        var (source, impact) = await PrepareCorrectionAsync(sourceId, input);
        await _sources.SaveAsync(source);
        return impact;
    }

    /// <summary>Only a source that never counted in a past month can be deleted; the others are finished.</summary>
    public async Task DeleteSourceAsync(int id)
    {
        var entity = await FindAsync(id);

        // Allocations and reserves can be a percentage of this source; the database would reject the delete.
        var plans = await _plans.GetAllWithAllocationsAsync();
        if (plans.Any(p => p.SavingsIncomeSourceId == id || p.Allocations.Any(a => a.IncomeSourceId == id)))
            throw new InvalidOperationException("La fuente se usa en un plan y no se puede eliminar. Para que deje de contar, póngale fecha de fin.");
        if ((await _incomes.ListAsync(i => i.IncomeSourceId == id)).Count > 0)
            throw new InvalidOperationException("La fuente ya tiene ingresos confirmados y no se puede eliminar. Para que deje de contar, póngale fecha de fin.");
        if (entity.IsActive && FirstDay(entity.StartDate) < CurrentMonth)
            throw new InvalidOperationException("La fuente ya cuenta en meses pasados y no se puede eliminar. Para que deje de contar, póngale fecha de fin.");

        await _sources.DeleteAsync(entity);
    }

    // ---------- IIncomeResolver ----------

    public async Task<IncomeSnapshot> LoadSnapshotAsync()
    {
        var sources = await _sources.GetAllWithRevisionsAsync();
        var revisions = sources.SelectMany(s => s.Revisions).ToList();
        var withheld = revisions.Any(r => r.AppliesSocialSecurity || r.AppliesIncomeTax || r.OtherDeductionsMonthly > 0);
        var currencies = revisions.Select(r => r.Currency);
        if (withheld)
            currencies = currencies.Append(Currency.DOP);
        var converter = await _currency.GetConverterAsync(currencies);
        return new IncomeSnapshot(sources, converter, withheld ? await LoadPayrollAsync() : null);
    }

    private async Task<PayrollTables> LoadPayrollAsync()
        => _payroll is null ? PayrollTables.Empty : await _payroll.LoadAsync();

    // ---------- Deductions ----------

    /// <summary>
    /// Deductions of what the form has typed, for a month. Null when nothing is withheld or there is no amount yet.
    /// Also tells the first later change of rates or scale that would change the net.
    /// </summary>
    public async Task<PayrollPreviewDto?> PreviewAsync(IncomeSourceInput input, int year, int month)
    {
        if (input.Amount <= 0 || (!input.AppliesSocialSecurity && !input.AppliesIncomeTax && input.OtherDeductionsMonthly <= 0))
            return null;

        var first = new DateOnly(year, month, 1);
        var tables = await LoadPayrollAsync();
        var converter = await _currency.GetConverterAsync(new[] { input.Currency, Currency.DOP });
        var snapshot = new IncomeSnapshot(new(), converter, tables);
        var revision = new IncomeSourceRevision
        {
            Amount = input.Amount, Currency = input.Currency, Frequency = input.Frequency,
            AppliesSocialSecurity = input.AppliesSocialSecurity, AppliesIncomeTax = input.AppliesIncomeTax,
            OtherDeductionsMonthly = input.OtherDeductionsMonthly,
            FirstPayDay = input.FirstPayDay, SecondPayDay = input.SecondPayDay
        };

        var preview = new PayrollPreviewDto { Current = snapshot.Payroll(revision, first)! };
        foreach (var date in tables.ChangesAfter(first))
        {
            var next = snapshot.Payroll(revision, date)!;
            if (next.NetMonthly != preview.Current.NetMonthly)
            {
                preview.NextChange = date;
                preview.NextNet = next.NetMonthly;
                break;
            }
        }

        return preview;
    }

    /// <summary>Gross, deductions and net of each source that withholds something in a month (monthly, DOP).</summary>
    public async Task<List<SourcePayrollDto>> GetPayrollBreakdownAsync(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        var snapshot = await LoadSnapshotAsync();
        var result = new List<SourcePayrollDto>();
        foreach (var source in snapshot.Sources.Where(s => s.HasIncomeIn(year, month)))
        {
            var revision = source.GetRevision(first)!;
            if (snapshot.Payroll(revision, first) is { } payroll)
                result.Add(new SourcePayrollDto { Name = source.Name, AppliesIncomeTax = revision.AppliesIncomeTax, Payroll = payroll });
        }

        return result;
    }

    /// <summary>What was and is expected to be withheld in each month of a year, in the base currency.</summary>
    public async Task<List<MonthDeductionsDto>> GetDeductionsByMonthAsync(int year)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var months = Enumerable.Range(1, 12).Select(m => new MonthDeductionsDto { Year = year, Month = m }).ToList();

        void Add(DateOnly date, IncomeDeductionsInput? parts, decimal net, decimal netInBase)
        {
            var row = months[date.Month - 1];
            var rate = net == 0 ? 0m : netInBase / net;
            decimal InBase(decimal value) => Math.Round(value * rate, 2, MidpointRounding.AwayFromZero);
            row.Gross += parts is null ? netInBase : InBase(parts.Gross);
            if (parts is null)
                return;

            row.Sfs += InBase(parts.Sfs);
            row.Afp += InBase(parts.Afp);
            row.Isr += InBase(parts.Isr);
            row.Other += InBase(parts.Other);
        }

        foreach (var income in await _incomes.ListAsync(i => i.IncomeKind != IncomeKind.Interest && i.Date >= from && i.Date <= to))
            Add(income.Date, income.DeductionMode is IncomeDeductionMode.Calculated or IncomeDeductionMode.CalculatedEdited ? Parts(income) : null,
                income.Amount, income.AmountInBase);

        foreach (var expected in await ExpectedAsync(await LoadSnapshotAsync(), from, to))
            Add(expected.Date, expected.Deductions, expected.Amount, expected.AmountInBase);

        return months;
    }

    /// <summary>ISR withheld on interest (a single, final payment) in a year or a month, in the base currency.</summary>
    public async Task<decimal> GetInterestWithholdingAsync(int year, int? month)
        => (await _incomes.ListAsync(i => i.IncomeKind == IncomeKind.Interest))
            .Where(i => i.Date.Year == year && (month is null || i.Date.Month == month))
            .Sum(i => Math.Round(i.IsrAmount * i.ExchangeRateUsed, 2, MidpointRounding.AwayFromZero));

    public async Task<IncomeSourceRevision?> GetRevisionAsync(int incomeSourceId, int year, int month)
        => (await LoadSnapshotAsync()).Revision(incomeSourceId, year, month);

    public async Task<decimal> GetMonthlyBaseAsync(int? incomeSourceId, int year, int month)
        => (await LoadSnapshotAsync()).MonthlyBase(incomeSourceId, year, month);

    public async Task<List<IncomeOccurrenceDto>> GetOccurrencesAsync(int year, int month)
    {
        var (from, to) = GetMonthRange(year, month);
        return (await LoadSnapshotAsync()).Occurrences(from, to);
    }

    // ---------- Incomes that arrived ----------

    public async Task<List<IncomeDto>> ListAsync(int year, int month)
    {
        var (from, to) = GetMonthRange(year, month);
        var items = await _incomes.ListAsync(i => i.IncludeInBudget && i.Date >= from && i.Date <= to);
        return items.OrderBy(i => i.Date).ThenBy(i => i.Id).Select(ToDto).ToList();
    }

    public async Task<IncomeDto?> GetByIdAsync(int id)
    {
        var income = await _incomes.GetByIdAsync(id);
        return income is null ? null : ToDto(income);
    }

    /// <summary>Money that arrived in an account. The account decides the currency.</summary>
    public async Task<IncomeDto> CreateAsync(IncomeInput input)
    {
        Validate(input);

        var entity = new Income();
        await ApplyAsync(entity, input);
        await ApplyLinkAsync(entity, input);
        await ApplyDeductionsAsync(entity, input);
        await _incomes.AddAsync(entity);
        return ToDto(entity);
    }

    /// <summary>The link to an occurrence is not changed by editing.</summary>
    public async Task<IncomeDto> UpdateAsync(int id, IncomeInput input)
    {
        Validate(input);

        var entity = await EditableAsync(id);
        var before = entity.Amount;
        await ApplyAsync(entity, input);
        if (input.Deductions is { } parts)
            SetDeductions(entity, parts, IncomeDeductionMode.CalculatedEdited);
        else if (entity.Amount != before || entity.DeductionMode is not (IncomeDeductionMode.Calculated or IncomeDeductionMode.CalculatedEdited))
            SetNetEntered(entity);
        await _incomes.UpdateAsync(entity);
        return ToDto(entity);
    }

    /// <summary>Deletes it. When it confirmed an occurrence, that occurrence is expected again.</summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await EditableAsync(id);
        await _incomes.DeleteAsync(entity);
    }

    private async Task<Income> EditableAsync(int id)
    {
        var entity = await _incomes.GetByIdAsync(id) ?? throw new InvalidOperationException("El ingreso no existe.");
        if (entity.IncomeKind == IncomeKind.Interest)
            throw new InvalidOperationException("Es el interés de un certificado: se ajusta desde el certificado.");
        return entity;
    }

    // ---------- Expected incomes ----------

    /// <summary>Occurrences of the recurring sources in a month that nobody confirmed or skipped.</summary>
    public async Task<List<ExpectedIncomeDto>> GetExpectedAsync(int year, int month)
    {
        var (from, to) = GetMonthRange(year, month);
        return await ExpectedAsync(await LoadSnapshotAsync(), from, to);
    }

    /// <summary>Says that occurrence did not happen: it stops counting and is not asked for again.</summary>
    public async Task SkipAsync(int sourceId, DateOnly occurrenceDate)
    {
        var snapshot = await LoadSnapshotAsync();
        if (!snapshot.Occurrences(occurrenceDate, occurrenceDate).Any(o => o.SourceId == sourceId))
            throw new InvalidOperationException("Esa fecha no corresponde a un ingreso esperado.");
        if ((await _incomes.ListAsync(i => i.IncomeSourceId == sourceId && i.OccurrenceDate == occurrenceDate)).Count > 0)
            throw new InvalidOperationException("Ese ingreso ya está confirmado.");
        if ((await _skipped.ListAsync(s => s.IncomeSourceId == sourceId && s.OccurrenceDate == occurrenceDate)).Count > 0)
            return;

        await _skipped.AddAsync(new SkippedOccurrence { IncomeSourceId = sourceId, OccurrenceDate = occurrenceDate });
    }

    public async Task UnskipAsync(int sourceId, DateOnly occurrenceDate)
    {
        foreach (var skip in await _skipped.ListAsync(s => s.IncomeSourceId == sourceId && s.OccurrenceDate == occurrenceDate))
            await _skipped.DeleteAsync(skip);
    }

    /// <summary>
    /// Confirms by itself the occurrences of the sources marked for it whose date arrived, once each, in their
    /// account. Only those from the day the source was created on. Returns how many were confirmed.
    /// </summary>
    public async Task<int> AutoConfirmDueAsync()
    {
        var snapshot = await LoadSnapshotAsync();
        var auto = snapshot.Sources.Where(s => s.AutoConfirm && s.IsActive && s.DefaultAccountId is not null).ToList();
        if (auto.Count == 0)
            return 0;

        var today = _dateProvider.Today;
        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id);
        var created = 0;
        foreach (var source in auto)
        {
            if (!accounts.TryGetValue(source.DefaultAccountId!.Value, out var account) || !account.IsActive)
                continue;

            var since = source.StartDate;
            var createdOn = DateOnly.FromDateTime(source.CreatedAtUtc.ToLocalTime());
            if (createdOn > since)
                since = createdOn;

            var due = (await ExpectedAsync(snapshot, since, today))
                .Where(e => e.IncomeSourceId == source.Id && e.Date <= today && e.Date >= account.OpeningDate);
            foreach (var expected in due)
            {
                var amount = expected.Amount;
                if (account.Currency != expected.Currency)
                    amount = Math.Round(expected.AmountInBase / await _currency.GetRateAsync(account.Currency, expected.Date), 2, MidpointRounding.AwayFromZero);

                try
                {
                    await CreateAsync(new IncomeInput
                    {
                        Description = source.Name,
                        Amount = amount,
                        AccountId = account.Id,
                        Date = expected.Date,
                        IncomeSourceId = source.Id,
                        OccurrenceDate = expected.Date
                    });
                    created++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                {
                    // Already confirmed by another circuit, or the account cannot take it: it waits for the user.
                }
            }
        }

        return created;
    }

    private async Task<List<ExpectedIncomeDto>> ExpectedAsync(IncomeSnapshot snapshot, DateOnly from, DateOnly to)
    {
        var today = _dateProvider.Today;
        var confirmed = (await _incomes.ListAsync(i => i.IncomeSourceId != null && i.OccurrenceDate >= from && i.OccurrenceDate <= to))
            .Select(i => (i.IncomeSourceId!.Value, i.OccurrenceDate!.Value))
            .ToHashSet();
        var skipped = (await _skipped.ListAsync(s => s.IncomeSourceId != null && s.OccurrenceDate >= from && s.OccurrenceDate <= to))
            .Select(s => (s.IncomeSourceId!.Value, s.OccurrenceDate))
            .ToHashSet();
        var defaults = snapshot.Sources.ToDictionary(s => s.Id, s => s.DefaultAccountId);
        var automatic = snapshot.Sources.Where(s => s.AutoConfirm && s.DefaultAccountId is not null).Select(s => s.Id).ToHashSet();

        return snapshot.Occurrences(from, to)
            .Where(o => !confirmed.Contains((o.SourceId, o.Date)) && !skipped.Contains((o.SourceId, o.Date)))
            .Select(o => new ExpectedIncomeDto
            {
                IncomeSourceId = o.SourceId,
                Name = o.Name,
                Date = o.Date,
                Amount = o.Amount,
                Currency = o.Currency,
                AmountInBase = o.AmountInBase,
                Deductions = o.Deductions,
                DefaultAccountId = defaults.GetValueOrDefault(o.SourceId),
                AutoConfirm = automatic.Contains(o.SourceId),
                State = o.Date <= today ? OccurrenceState.ToConfirm : OccurrenceState.Scheduled
            })
            .OrderBy(e => e.Date)
            .ToList();
    }

    // ---------- Totals ----------

    /// <summary>
    /// Income of a month (rule 5.1): what arrived, plus what is still expected from the recurring sources
    /// (an occurrence that was confirmed counts with what really arrived, a skipped one counts for nothing).
    /// </summary>
    public async Task<MonthlyIncomeDto> GetMonthlyIncomeAsync(int year, int month)
    {
        var (from, to) = GetMonthRange(year, month);
        var result = new MonthlyIncomeDto { Year = year, Month = month };

        foreach (var income in (await _incomes.ListAsync(i => i.IncludeInBudget && i.Date >= from && i.Date <= to)).OrderBy(i => i.Date).ThenBy(i => i.Id))
        {
            result.Lines.Add(new IncomeLineDto
            {
                Name = income.Description,
                IsRecurring = income.IncomeSourceId is not null,
                SourceId = income.IncomeSourceId ?? income.Id,
                IncomeId = income.Id,
                AccountId = income.AccountId,
                Date = income.Date,
                Amount = income.Amount,
                Currency = income.Currency,
                Occurrences = 1,
                AmountInBase = income.AmountInBase
            });
        }

        foreach (var group in (await GetExpectedAsync(year, month)).GroupBy(e => e.IncomeSourceId))
        {
            var first = group.First();
            result.Lines.Add(new IncomeLineDto
            {
                Name = first.Name,
                IsRecurring = true,
                SourceId = first.IncomeSourceId,
                Date = group.Min(e => e.Date),
                Amount = first.Amount,
                Currency = first.Currency,
                Occurrences = group.Count(),
                AmountInBase = group.Sum(e => e.AmountInBase),
                State = group.Any(e => e.State == OccurrenceState.ToConfirm) ? OccurrenceState.ToConfirm : OccurrenceState.Scheduled
            });
        }

        result.RecurringTotal = result.Lines.Where(l => l.IsRecurring).Sum(l => l.AmountInBase);
        result.OneTimeTotal = result.Lines.Where(l => !l.IsRecurring).Sum(l => l.AmountInBase);
        result.Total = result.RecurringTotal + result.OneTimeTotal;
        return result;
    }

    /// <summary>Monthly equivalent, in the base currency, of the recurring sources with income this month.</summary>
    public async Task<decimal> GetRecurringMonthlyTotalAsync()
        => await GetMonthlyBaseAsync(null, CurrentMonth.Year, CurrentMonth.Month);

    /// <summary>Monthly equivalent of every source in a month, plus their total.</summary>
    public async Task<IncomeBasesDto> GetIncomeBasesAsync(int year, int month)
        => (await LoadSnapshotAsync()).Bases(year, month);

    /// <summary>
    /// Projected income for [from, to], keyed by the first day of each month it touches: the occurrences still
    /// expected (with their scheduled changes) plus the income that already arrived in it.
    /// </summary>
    public async Task<Dictionary<DateOnly, decimal>> GetProjectedIncomeByMonthAsync(DateOnly from, DateOnly to)
    {
        var result = new Dictionary<DateOnly, decimal>();
        if (to < from)
            return result;

        for (var month = FirstDay(from); month <= to; month = month.AddMonths(1))
            result[month] = 0m;

        foreach (var expected in await ExpectedAsync(await LoadSnapshotAsync(), from, to))
            result[FirstDay(expected.Date)] += expected.AmountInBase;

        foreach (var income in await _incomes.ListAsync(i => i.IncludeInBudget && i.Date >= from && i.Date <= to))
            result[FirstDay(income.Date)] += income.AmountInBase;

        return result;
    }

    // ---------- Changes to a source ----------

    private async Task<(IncomeSource Source, PastImpactDto Impact)> PrepareUpdateAsync(int id, IncomeSourceInput input)
    {
        Validate(input);
        await EnsureDefaultAccountAsync(input);

        var source = await FindAsync(id);
        var before = await FindAsync(id);
        var shown = ShownRevision(source);
        var valuesChanged = shown.Amount != input.Amount || shown.Currency != input.Currency || shown.Frequency != input.Frequency
            || shown.AppliesSocialSecurity != input.AppliesSocialSecurity || shown.AppliesIncomeTax != input.AppliesIncomeTax
            || shown.OtherDeductionsMonthly != input.OtherDeductionsMonthly
            || (input.Frequency == Frequency.Biweekly
                && (shown.FirstPayDay != input.FirstPayDay || shown.SecondPayDay != input.SecondPayDay));

        Apply(source, input);

        // A start moved back takes the first values with it.
        var first = source.Revisions.MinBy(r => r.EffectiveFrom)!;
        if (FirstDay(source.StartDate) < first.EffectiveFrom)
            first.EffectiveFrom = FirstDay(source.StartDate);

        if (valuesChanged)
        {
            var month = ChangeMonth(source.StartDate, input.ChangeFrom ?? CurrentMonth);
            SetRevision(source, month, new IncomeSourceRevision
            {
                Amount = input.Amount, Currency = input.Currency, Frequency = input.Frequency, Note = input.ChangeNote,
                AppliesSocialSecurity = input.AppliesSocialSecurity, AppliesIncomeTax = input.AppliesIncomeTax,
                OtherDeductionsMonthly = input.OtherDeductionsMonthly,
                FirstPayDay = input.FirstPayDay, SecondPayDay = input.SecondPayDay
            });
        }

        return (source, Impact(before, source));
    }

    private async Task<(IncomeSource Source, PastImpactDto Impact)> PrepareCorrectionAsync(int sourceId, IncomeRevisionInput input)
    {
        ValidateValues(input.Amount, input.Currency, input.Frequency);
        ValidatePayDays(input.Frequency, input.FirstPayDay, input.SecondPayDay);
        var from = FirstDay(input.EffectiveFrom);
        var until = input.Until is { } end ? FirstDay(end) : (DateOnly?)null;
        if (until < from)
            throw new ArgumentException("El último mes no puede ser anterior al primero.");

        var source = await FindAsync(sourceId);
        var before = await FindAsync(sourceId);

        if (until is { } last)
        {
            // What applied after the corrected range must stay as it was.
            var next = last.AddMonths(1);
            var kept = source.GetRevision(next) ?? source.Revisions.MinBy(r => r.EffectiveFrom)!;
            var values = Copy(kept);

            source.Revisions.RemoveAll(r => r.EffectiveFrom >= from && r.EffectiveFrom <= last);
            if (source.Revisions.All(r => r.EffectiveFrom != next))
                SetRevision(source, next, values);
        }

        SetRevision(source, from, ValuesOf(input));

        // Recording values from before the start means the income started then.
        if (from < FirstDay(source.StartDate))
        {
            var day = Math.Min(source.StartDate.Day, DateTime.DaysInMonth(from.Year, from.Month));
            source.StartDate = new DateOnly(from.Year, from.Month, day);
        }

        return (source, Impact(before, source));
    }

    /// <summary>Revisions start this month or later; a source that has not started changes from its start.</summary>
    private DateOnly ChangeMonth(DateOnly startDate, DateOnly requested)
    {
        var month = FirstDay(requested);
        if (month < CurrentMonth)
            throw new ArgumentException("Para cambiar meses pasados usa «Corregir historial».");

        var start = FirstDay(startDate);
        return month < start ? start : month;
    }

    private static IncomeSourceRevision ValuesOf(IncomeRevisionInput input) => new()
    {
        Amount = input.Amount, Currency = input.Currency, Frequency = input.Frequency, Note = input.Note,
        AppliesSocialSecurity = input.AppliesSocialSecurity, AppliesIncomeTax = input.AppliesIncomeTax,
        OtherDeductionsMonthly = input.OtherDeductionsMonthly,
        FirstPayDay = input.FirstPayDay, SecondPayDay = input.SecondPayDay
    };

    private static IncomeSourceRevision Copy(IncomeSourceRevision r) => new()
    {
        Amount = r.Amount, Currency = r.Currency, Frequency = r.Frequency, Note = r.Note,
        AppliesSocialSecurity = r.AppliesSocialSecurity, AppliesIncomeTax = r.AppliesIncomeTax,
        OtherDeductionsMonthly = r.OtherDeductionsMonthly,
        FirstPayDay = r.FirstPayDay, SecondPayDay = r.SecondPayDay
    };

    private static void SetRevision(IncomeSource source, DateOnly month, IncomeSourceRevision values)
    {
        var revision = source.Revisions.FirstOrDefault(r => r.EffectiveFrom == month);
        if (revision is null)
        {
            revision = new IncomeSourceRevision { IncomeSourceId = source.Id, EffectiveFrom = month };
            source.Revisions.Add(revision);
        }

        revision.Amount = values.Amount;
        revision.Currency = values.Currency;
        revision.Frequency = values.Frequency;
        revision.Note = string.IsNullOrWhiteSpace(values.Note) ? null : values.Note.Trim();
        revision.AppliesSocialSecurity = values.AppliesSocialSecurity;
        revision.AppliesIncomeTax = values.AppliesIncomeTax;
        revision.OtherDeductionsMonthly = values.OtherDeductionsMonthly;
        revision.FirstPayDay = values.FirstPayDay;
        revision.SecondPayDay = values.SecondPayDay;
    }

    private PastImpactDto Impact(IncomeSource before, IncomeSource after)
    {
        var impact = new PastImpactDto();
        var start = before.StartDate < after.StartDate ? before.StartDate : after.StartDate;

        for (var month = FirstDay(start); month < CurrentMonth; month = month.AddMonths(1))
        {
            if (Signature(before, month) != Signature(after, month))
                impact.Months.Add(month);
        }

        if (impact.Months.Count > 0)
        {
            var count = impact.Months.Count == 1 ? "1 mes pasado" : $"{impact.Months.Count} meses pasados";
            var range = impact.Months.Count == 1
                ? MonthText(impact.Months[0])
                : $"{MonthText(impact.Months[0])} a {MonthText(impact.Months[^1])}";
            impact.Warning = $"Esto cambiará la evaluación de {count} ({range}).";
        }

        return impact;
    }

    /// <summary>Everything a month's calculations read from a source.</summary>
    private static string Signature(IncomeSource source, DateOnly month)
    {
        if (!source.HasIncomeIn(month.Year, month.Month))
            return string.Empty;

        var revision = source.GetRevision(month)!;
        var dates = IncomeSchedule.GetOccurrences(
            source.StartDate, revision.Frequency, source.EndDate, month, month.AddMonths(1).AddDays(-1),
            revision.FirstPayDay, revision.SecondPayDay);
        return FormattableString.Invariant(
            $"{revision.AppliesSocialSecurity}|{revision.AppliesIncomeTax}|{revision.OtherDeductionsMonthly:0.00}|{revision.Amount:0.00}|{revision.Currency}|{revision.Frequency}|{string.Join(",", dates.Select(d => d.Day))}");
    }

    // ---------- Helpers ----------

    private async Task<IncomeSource> FindAsync(int id)
        => (await _sources.GetAllWithRevisionsAsync()).FirstOrDefault(s => s.Id == id)
           ?? throw new InvalidOperationException("La fuente de ingreso no existe.");

    /// <summary>The values the list shows: those of this month, or the first ones.</summary>
    private IncomeSourceRevision ShownRevision(IncomeSource source)
        => source.GetRevision(CurrentMonth) ?? source.Revisions.MinBy(r => r.EffectiveFrom)!;

    private static DateOnly FirstDay(DateOnly date) => new(date.Year, date.Month, 1);

    private static string MonthText(DateOnly date) => date.ToString("MMMM yyyy", Culture);

    private static (DateOnly From, DateOnly To) GetMonthRange(int year, int month)
    {
        if (year < 1 || year > 9999 || month < 1 || month > 12)
            throw new ArgumentException("El mes no es válido.");

        var from = new DateOnly(year, month, 1);
        return (from, new DateOnly(year, month, DateTime.DaysInMonth(year, month)));
    }

    private static void Validate(IncomeSourceInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException("El nombre es obligatorio.");
        ValidateValues(input.Amount, input.Currency, input.Frequency);
        ValidatePayDays(input.Frequency, input.FirstPayDay, input.SecondPayDay);
        if (input.OtherDeductionsMonthly < 0)
            throw new ArgumentException("Los otros descuentos no pueden ser negativos.");
        if (input.EndDate is not null && input.EndDate < input.StartDate)
            throw new ArgumentException("La fecha de fin no puede ser anterior a la de inicio.");
    }

    private static void ValidateValues(decimal amount, Currency currency, Frequency frequency)
    {
        if (amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (!Enum.IsDefined(currency) || !Enum.IsDefined(frequency))
            throw new ArgumentException("La moneda o la frecuencia no son válidas.");
    }

    private static void ValidatePayDays(Frequency frequency, int first, int second)
    {
        // The first one stays under 28 so both payments fall on different dates even in February.
        if (frequency == Frequency.Biweekly && (first < 1 || first > 27 || second <= first || second > 31))
            throw new ArgumentException("El primer día de pago va del 1 al 27 y el segundo debe ser posterior, hasta el 31.");
    }

    private static void Validate(IncomeInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Description))
            throw new ArgumentException("La descripción es obligatoria.");
        if (input.Amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (input.AccountId <= 0)
            throw new ArgumentException("Elige la cuenta donde entró.");
    }

    private async Task EnsureDefaultAccountAsync(IncomeSourceInput input)
    {
        if (input.AutoConfirm && input.DefaultAccountId is null)
            throw new InvalidOperationException("Para confirmarlo automáticamente elige la cuenta donde entra.");
        if (input.DefaultAccountId is { } id && await _accounts.GetByIdAsync(id) is null)
            throw new InvalidOperationException("La cuenta no existe.");
    }
    private static void Apply(IncomeSource entity, IncomeSourceInput input)
    {
        entity.Name = input.Name.Trim();
        entity.StartDate = input.StartDate;
        entity.EndDate = input.EndDate;
        entity.IsActive = input.IsActive;
        entity.DefaultAccountId = input.DefaultAccountId;
        entity.AutoConfirm = input.AutoConfirm;
    }

    private async Task ApplyAsync(Income entity, IncomeInput input)
    {
        var account = await _accounts.GetByIdAsync(input.AccountId)
            ?? throw new InvalidOperationException("La cuenta no existe.");
        if (!account.IsActive)
            throw new InvalidOperationException($"La cuenta «{account.Name}» está desactivada.");
        if (input.Date == default)
            throw new ArgumentException("La fecha es obligatoria.");
        if (input.Date < account.OpeningDate)
            throw new InvalidOperationException($"La cuenta «{account.Name}» empieza el {account.OpeningDate:d}: no puede tener ingresos anteriores.");

        entity.Description = input.Description.Trim();
        entity.Amount = input.Amount;
        entity.Currency = account.Currency;
        entity.Date = input.Date;
        if (account.AccountType == AccountType.Certificate)
            throw new InvalidOperationException("Un certificado no recibe ingresos directos.");
        entity.AccountId = account.Id;
        entity.AmountInBase = await _currency.ConvertToBaseAsync(input.Amount, account.Currency, input.Date);
        entity.ExchangeRateUsed = await _currency.GetRateAsync(account.Currency, input.Date);
    }

    /// <summary>Links the income to the occurrence it confirms, if any, once.</summary>
    private async Task ApplyLinkAsync(Income entity, IncomeInput input)
    {
        if (input.IncomeSourceId is not { } sourceId)
            return;

        var snapshot = await LoadSnapshotAsync();
        if (input.OccurrenceDate is not { } occurrence
            || !snapshot.Occurrences(occurrence, occurrence).Any(o => o.SourceId == sourceId))
            throw new InvalidOperationException("Esa fecha no corresponde a un ingreso esperado.");
        if ((await _incomes.ListAsync(i => i.IncomeSourceId == sourceId && i.OccurrenceDate == occurrence)).Count > 0)
            throw new InvalidOperationException("Ese ingreso ya está confirmado.");

        entity.IncomeSourceId = sourceId;
        entity.OccurrenceDate = occurrence;
        entity.IncomeKind = IncomeKind.Salary;
    }

    private IncomeSourceDto WithNet(IncomeSourceDto dto, IncomeSnapshot snapshot)
    {
        var revision = ShownRevision(snapshot.Sources.First(s => s.Id == dto.Id));
        var month = revision.EffectiveFrom > CurrentMonth ? revision.EffectiveFrom : CurrentMonth;
        if (snapshot.Payroll(revision, month) is { GrossMonthly: > 0 } payroll)
            dto.NetAmount = Math.Round(revision.Amount * payroll.NetMonthly / payroll.GrossMonthly, 2, MidpointRounding.AwayFromZero);
        return dto;
    }

    /// <summary>
    /// A confirmed occurrence keeps its calculation when it arrived as calculated; a different amount is just the
    /// net the user typed.
    /// </summary>
    private async Task ApplyDeductionsAsync(Income entity, IncomeInput input)
    {
        SetNetEntered(entity);
        if (input.Deductions is { } typed)
        {
            SetDeductions(entity, typed, IncomeDeductionMode.CalculatedEdited);
            return;
        }

        if (entity.IncomeSourceId is not { } sourceId || entity.OccurrenceDate is not { } date)
            return;

        var occurrence = (await LoadSnapshotAsync()).Occurrences(date, date).First(o => o.SourceId == sourceId);
        if (occurrence.Deductions is { } parts && occurrence.Currency == entity.Currency && occurrence.Amount == entity.Amount)
            SetDeductions(entity, parts, IncomeDeductionMode.Calculated);
    }

    private static void SetNetEntered(Income entity)
    {
        entity.GrossAmount = entity.Amount;
        entity.SfsAmount = entity.AfpAmount = entity.IsrAmount = entity.OtherDeductions = 0m;
        entity.DeductionMode = IncomeDeductionMode.NetEntered;
    }

    private static void SetDeductions(Income entity, IncomeDeductionsInput parts, IncomeDeductionMode mode)
    {
        if (parts.Gross <= 0 || parts.Sfs < 0 || parts.Afp < 0 || parts.Isr < 0 || parts.Net != entity.Amount)
            throw new ArgumentException("El bruto menos los descuentos debe ser igual al monto recibido.");

        entity.GrossAmount = parts.Gross;
        entity.SfsAmount = parts.Sfs;
        entity.AfpAmount = parts.Afp;
        entity.IsrAmount = parts.Isr;
        entity.OtherDeductions = parts.Other;
        entity.DeductionMode = mode;
    }

    private static IncomeDeductionsInput Parts(Income i) => new()
    {
        Gross = i.GrossAmount, Sfs = i.SfsAmount, Afp = i.AfpAmount, Isr = i.IsrAmount, Other = i.OtherDeductions
    };
    private IncomeSourceDto ToDto(IncomeSource source)
    {
        var shown = ShownRevision(source);
        var revisions = source.Revisions.OrderBy(r => r.EffectiveFrom).Select(ToDto).ToList();
        return new IncomeSourceDto
        {
            Id = source.Id,
            Name = source.Name,
            Amount = shown.Amount,
            Currency = shown.Currency,
            Frequency = shown.Frequency,
            AppliesSocialSecurity = shown.AppliesSocialSecurity,
            AppliesIncomeTax = shown.AppliesIncomeTax,
            OtherDeductionsMonthly = shown.OtherDeductionsMonthly,
            FirstPayDay = shown.FirstPayDay,
            SecondPayDay = shown.SecondPayDay,
            NetAmount = shown.Amount,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            IsActive = source.IsActive,
            DefaultAccountId = source.DefaultAccountId,
            AutoConfirm = source.AutoConfirm,
            NextRevision = revisions.FirstOrDefault(r => r.EffectiveFrom > shown.EffectiveFrom && r.EffectiveFrom > CurrentMonth),
            Revisions = revisions
        };
    }

    private static IncomeRevisionDto ToDto(IncomeSourceRevision r) => new()
    {
        EffectiveFrom = r.EffectiveFrom,
        Amount = r.Amount,
        Currency = r.Currency,
        Frequency = r.Frequency,
        Note = r.Note,
        AppliesSocialSecurity = r.AppliesSocialSecurity,
        AppliesIncomeTax = r.AppliesIncomeTax,
        OtherDeductionsMonthly = r.OtherDeductionsMonthly,
        FirstPayDay = r.FirstPayDay, SecondPayDay = r.SecondPayDay
    };

    private static IncomeDto ToDto(Income i) => new()
    {
        Id = i.Id,
        Description = i.Description,
        Amount = i.Amount,
        Currency = i.Currency,
        AmountInBase = i.AmountInBase,
        Date = i.Date,
        AccountId = i.AccountId,
        IncomeSourceId = i.IncomeSourceId,
        OccurrenceDate = i.OccurrenceDate,
        DeductionMode = i.DeductionMode,
        Deductions = i.DeductionMode is IncomeDeductionMode.Calculated or IncomeDeductionMode.CalculatedEdited ? Parts(i) : null
    };}
