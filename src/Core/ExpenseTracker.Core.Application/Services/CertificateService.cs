using ExpenseTracker.Core.Application.DTOs.Certificates;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>Financial certificates: opening, changes, end of term and what is shown about them.</summary>
public class CertificateService
{
    private const int MaturityNoticeDays = 15;
    private const int InterestNoticeDays = 7;

    private readonly CertificateInterestService _interest;
    private readonly IRepository<Certificate> _certificates;
    private readonly IRepository<CertificateRate> _rates;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Transfer> _transfers;
    private readonly IRepository<Expense> _expenses;
    private readonly AccountBalanceService _balances;
    private readonly CreditCardService _cards;
    private readonly ICertificateReferenceProvider _reference;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public CertificateService(
        CertificateInterestService interest,
        IRepository<Certificate> certificates,
        IRepository<CertificateRate> rates,
        IRepository<Account> accounts,
        IRepository<Transfer> transfers,
        IRepository<Expense> expenses,
        AccountBalanceService balances,
        CreditCardService cards,
        ICertificateReferenceProvider reference,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _interest = interest;
        _certificates = certificates;
        _rates = rates;
        _accounts = accounts;
        _transfers = transfers;
        _expenses = expenses;
        _balances = balances;
        _cards = cards;
        _reference = reference;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    private DateOnly Today => _dateProvider.Today;

    // ---------- Opening ----------

    /// <summary>What the form shows while it is filled in. Null while there is not enough to calculate.</summary>
    public async Task<CertificatePreviewDto?> PreviewAsync(CertificateInput input)
    {
        if (input.InitialAmount <= 0 || input.AnnualRate <= 0 || input.AnnualRate >= 100
            || input.TermMonths is < 1 or > 120 || input.OpeningDate.Year < 1950 || input.OpeningDate > Today)
            return null;

        var tables = await _reference.LoadAsync();
        var certificate = Build(input, tables);
        if (certificate.MaturityDate <= certificate.OpeningDate)
            return null;

        certificate.Rates.Add(new CertificateRate { EffectiveFrom = certificate.OpeningDate, AnnualRate = input.AnnualRate });
        var periods = CertificateCalculator.Project(certificate, tables);
        var withholding = tables.WithholdingOn(Today);
        return new CertificatePreviewDto
        {
            MaturityDate = certificate.MaturityDate,
            WithholdingRate = input.WithholdingApplies ? withholding : 0m,
            EffectiveRate = CertificateCalculator.EffectiveRate(input.AnnualRate, input.WithholdingApplies, withholding),
            FirstPayment = periods.FirstOrDefault()?.PaymentDate,
            NetAtMaturity = periods.Sum(p => p.Net),
            FinalBalance = periods.Count == 0 ? input.InitialAmount : periods[^1].NewPrincipal,
            PastPayments = periods.Count(p => p.PaymentDate <= Today)
        };
    }

    /// <summary>Returns the id of the account of the certificate.</summary>
    public async Task<int> CreateAsync(CertificateInput input)
    {
        var name = await ValidateNameAsync(input.Name, null);
        if (input.InitialAmount <= 0)
            throw new ArgumentException("El monto inicial debe ser mayor que cero.");
        if (input.TermMonths is < 1 or > 120)
            throw new ArgumentException("El plazo va de 1 a 120 meses.");
        ValidateRate(input.AnnualRate);
        ValidateEffective(input.BankEffectiveAnnualRate);
        if (!Enum.IsDefined(input.Currency) || !Enum.IsDefined(input.PaymentFrequency)
            || !Enum.IsDefined(input.PayoutMode) || !Enum.IsDefined(input.DayCountBasis))
            throw new ArgumentException("Hay una opción que no es válida.");
        if (input.OpeningDate == default || input.OpeningDate > Today)
            throw new ArgumentException("La fecha de apertura es obligatoria y no puede ser futura.");

        var tables = await _reference.LoadAsync();
        var certificate = Build(input, tables);
        if (certificate.MaturityDate <= certificate.OpeningDate)
            throw new ArgumentException("El vencimiento debe ser posterior a la apertura.");
        if (input.PayoutMode == InterestPayoutMode.PayToAccount)
            await PayoutAccountAsync(input.PayoutAccountId, input.Currency);

        if (input.SourceAccountId is { } sourceId)
        {
            var source = await ActiveBankOrCashAsync(sourceId, input.Currency);
            if (input.OpeningDate < source.OpeningDate)
                throw new ArgumentException($"La cuenta «{source.Name}» empieza el {source.OpeningDate:d}.");
        }

        var accountDate = certificate.OpeningDate;
        var openingBalance = input.SourceAccountId is null ? input.InitialAmount : 0m;

        var past = CertificateCalculator.PaymentDates(certificate, tables).Where(d => d <= Today).ToList();
        if (input.SourceAccountId is null && !input.GenerateHistory && past.Count > 0)
        {
            if (input.CurrentBalance <= 0 || input.InterestEarned < 0)
                throw new ArgumentException("Escribe el saldo actual y el interés ganado hasta hoy.");

            certificate.TrackedFrom = past[^1];
            certificate.OpeningPrincipal = input.CurrentBalance;
            certificate.PriorInterest = input.InterestEarned;
            accountDate = past[^1];
            openingBalance = input.CurrentBalance;
        }

        // Fail before creating anything when there is no exchange rate for the interest.
        await _currency.GetRateAsync(input.Currency, Today);

        var account = new Account
        {
            Name = name,
            AccountType = AccountType.Certificate,
            Purpose = AccountPurpose.Savings,
            Currency = input.Currency,
            OpeningBalance = openingBalance,
            OpeningDate = accountDate,
            IsActive = true
        };
        await _accounts.AddAsync(account);

        certificate.AccountId = account.Id;
        await _certificates.AddAsync(certificate);
        await _rates.AddAsync(new CertificateRate { CertificateId = certificate.Id, EffectiveFrom = certificate.OpeningDate, AnnualRate = input.AnnualRate });

        if (input.SourceAccountId is { } from)
        {
            await _transfers.AddAsync(new Transfer
            {
                FromAccountId = from, ToAccountId = account.Id, AmountFrom = input.InitialAmount, AmountTo = input.InitialAmount,
                Date = input.OpeningDate, Description = "Apertura de certificado"
            });
        }

        await _interest.ProcessDueAsync();
        return account.Id;
    }

    private static Certificate Build(CertificateInput input, CertificateTables tables) => new()
    {
        Institution = string.IsNullOrWhiteSpace(input.Institution) ? null : input.Institution.Trim(),
        InitialAmount = input.InitialAmount,
        TermMonths = input.TermMonths,
        OpeningDate = input.OpeningDate,
        MaturityDate = input.MaturityDate
            ?? CertificateCalculator.SuggestedMaturity(input.OpeningDate, input.TermMonths, input.AdjustToBusinessDay, tables),
        BankEffectiveAnnualRate = input.BankEffectiveAnnualRate,
        PaymentFrequency = input.PaymentFrequency,
        PayoutMode = input.PayoutMode,
        PayoutAccountId = input.PayoutMode == InterestPayoutMode.PayToAccount ? input.PayoutAccountId : null,
        DayCountBasis = input.DayCountBasis,
        AdjustToBusinessDay = input.AdjustToBusinessDay,
        WithholdingApplies = input.WithholdingApplies,
        AutoRenew = input.AutoRenew
    };

    // ---------- Queries ----------

    /// <summary>The latest term of each certificate account.</summary>
    public async Task<List<CertificateDto>> ListAsync()
    {
        var all = await _interest.LoadAsync();
        if (all.Count == 0)
            return new List<CertificateDto>();

        var tables = await _reference.LoadAsync();
        var accounts = (await _accounts.ListAsync()).ToDictionary(a => a.Id);
        var balances = await _balances.GetBalancesAsync();
        return all.GroupBy(c => c.AccountId)
            .Select(g => ToDto(Latest(g), g.ToList(), accounts, balances, tables))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<CertificateDto?> GetByAccountAsync(int accountId)
        => (await ListAsync()).FirstOrDefault(c => c.AccountId == accountId);

    private static Certificate Latest(IEnumerable<Certificate> terms)
        => terms.OrderByDescending(c => c.OpeningDate).ThenByDescending(c => c.Id).First();

    private CertificateDto ToDto(Certificate c, List<Certificate> terms, Dictionary<int, Account> accounts,
        Dictionary<int, decimal> balances, CertificateTables tables)
    {
        var account = accounts[c.AccountId];
        var open = c.Status is CertificateStatus.Active or CertificateStatus.Matured;
        var projection = c.Status == CertificateStatus.Active ? CertificateCalculator.Project(c, tables) : new List<CertificatePeriod>();
        var accrued = c.Status == CertificateStatus.Active ? CertificateCalculator.Accrued(c, Today, tables) : null;
        var withholding = tables.WithholdingOn(Today);
        var rate = CertificateCalculator.RateOn(c, Today);
        var principal = CertificateCalculator.CurrentPrincipal(c);
        var totalNet = c.Payments.Sum(p => p.NetInterest) + projection.Sum(p => p.Net);
        var termDays = c.MaturityDate.DayNumber - c.OpeningDate.DayNumber;
        var elapsed = Math.Clamp(Today.DayNumber - c.OpeningDate.DayNumber, 0, Math.Max(0, termDays));

        return new CertificateDto
        {
            Id = c.Id,
            AccountId = c.AccountId,
            Name = account.Name,
            Institution = c.Institution,
            Currency = account.Currency,
            Status = c.Status,
            OpeningDate = c.OpeningDate,
            MaturityDate = c.MaturityDate,
            TermMonths = c.TermMonths,
            InitialAmount = c.InitialAmount,
            Balance = balances.GetValueOrDefault(c.AccountId),
            AccruedGross = accrued?.Gross ?? 0m,
            AccruedNet = accrued?.Net ?? 0m,
            EarnedGross = c.PriorInterest + c.Payments.Sum(p => p.GrossInterest),
            EarnedWithholding = c.Payments.Sum(p => p.Withholding),
            EarnedNet = c.PriorInterest + c.Payments.Sum(p => p.NetInterest),
            NextPaymentDate = projection.FirstOrDefault()?.PaymentDate,
            NextPaymentGross = projection.FirstOrDefault()?.Gross ?? 0m,
            NextPaymentNet = projection.FirstOrDefault()?.Net ?? 0m,
            AnnualRate = rate,
            EffectiveRate = CertificateCalculator.EffectiveRate(rate, c.WithholdingApplies, withholding),
            BankEffectiveAnnualRate = c.BankEffectiveAnnualRate,
            WithholdingRate = c.WithholdingApplies ? withholding : 0m,
            PaymentFrequency = c.PaymentFrequency,
            PayoutMode = c.PayoutMode,
            PayoutAccountId = c.PayoutAccountId,
            PayoutAccountName = c.PayoutAccountId is { } id && accounts.TryGetValue(id, out var payout) ? payout.Name : null,
            DayCountBasis = c.DayCountBasis,
            AutoRenew = c.AutoRenew,
            RateNeedsConfirmation = c.RateNeedsConfirmation && open,
            ProjectedNet = totalNet,
            ProjectedBalance = projection.Count == 0 ? principal : projection[^1].NewPrincipal,
            AnnualizedNetReturn = Annualized(c, totalNet),
            DaysToMaturity = c.MaturityDate.DayNumber - Today.DayNumber,
            TermProgressPercent = termDays <= 0 ? 100 : elapsed * 100 / termDays,
            CanDelete = terms.Count == 1 && c.Payments.Count == 0 && open,
            Payments = c.Payments.OrderByDescending(p => p.PaymentDate).Select(p => new CertificatePaymentDto
            {
                Id = p.Id, PaymentDate = p.PaymentDate, Days = p.Days, PrincipalBase = p.PrincipalBase, Gross = p.GrossInterest,
                Withholding = p.Withholding, Net = p.NetInterest, PayoutMode = p.PayoutMode, IsAdjusted = p.IsAdjusted
            }).ToList(),
            Projection = projection,
            Rates = c.Rates.OrderByDescending(r => r.EffectiveFrom).Select(r => new CertificateRateDto
            {
                EffectiveFrom = r.EffectiveFrom, AnnualRate = r.AnnualRate, Note = r.Note,
                EffectiveRate = CertificateCalculator.EffectiveRate(r.AnnualRate, c.WithholdingApplies, withholding)
            }).ToList(),
            PreviousTerms = terms.Where(t => t.Id != c.Id).OrderByDescending(t => t.OpeningDate).Select(t => new CertificateTermDto
            {
                OpeningDate = t.OpeningDate, MaturityDate = t.MaturityDate, InitialAmount = t.InitialAmount,
                Gross = t.PriorInterest + t.Payments.Sum(p => p.GrossInterest), Status = t.Status
            }).ToList()
        };
    }

    /// <summary>
    /// (final / initial − 1) × base / days, in percent. The final amount counts every net payment, so a certificate
    /// that pays to an account is not shown as earning nothing.
    /// </summary>
    private static decimal Annualized(Certificate c, decimal totalNet)
    {
        var days = c.MaturityDate.DayNumber - c.StartDate.DayNumber;
        return days <= 0 || c.StartPrincipal <= 0
            ? 0m
            : Math.Round(totalNet / c.StartPrincipal * CertificateCalculator.BaseDays(c.DayCountBasis) / days * 100m, 2);
    }

    // ---------- Changes ----------

    public async Task UpdateAsync(int id, CertificateEditInput input)
    {
        var certificate = await OpenAsync(id);
        var account = await _accounts.GetByIdAsync(certificate.AccountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        var name = await ValidateNameAsync(input.Name, account.Id);
        ValidateEffective(input.BankEffectiveAnnualRate);

        if (input.MaturityDate != certificate.MaturityDate)
        {
            if (certificate.Status != CertificateStatus.Active || input.MaturityDate <= CertificateCalculator.LastCut(certificate))
                throw new InvalidOperationException("El vencimiento debe ser posterior al último pago de un certificado vigente.");
            certificate.MaturityDate = input.MaturityDate;
        }

        account.Name = name;
        await _accounts.UpdateAsync(account);
        certificate.Institution = string.IsNullOrWhiteSpace(input.Institution) ? null : input.Institution.Trim();
        certificate.AutoRenew = input.AutoRenew;
        certificate.BankEffectiveAnnualRate = input.BankEffectiveAnnualRate;
        await _certificates.UpdateAsync(certificate);
        await _interest.ProcessDueAsync();
    }

    public async Task<RateChangePreviewDto> PreviewRateChangeAsync(int id, decimal rate, DateOnly from)
    {
        var certificate = await ActiveAsync(id);
        ValidateRateChange(certificate, rate, from);

        var tables = await _reference.LoadAsync();
        var withholding = tables.WithholdingOn(Today);
        var before = CertificateCalculator.Project(certificate, tables).FirstOrDefault();
        var effectiveBefore = CertificateCalculator.EffectiveRate(
            CertificateCalculator.RateOn(certificate, from), certificate.WithholdingApplies, withholding);

        // A copy: the loaded list may be the stored one.
        certificate.Rates = certificate.Rates.Where(r => r.EffectiveFrom != from)
            .Append(new CertificateRate { EffectiveFrom = from, AnnualRate = rate }).ToList();
        var after = CertificateCalculator.Project(certificate, tables).FirstOrDefault();

        return new RateChangePreviewDto
        {
            NextGrossBefore = before?.Gross ?? 0m,
            NextGrossAfter = after?.Gross ?? 0m,
            EffectiveBefore = effectiveBefore,
            EffectiveAfter = CertificateCalculator.EffectiveRate(rate, certificate.WithholdingApplies, withholding)
        };
    }

    /// <summary>The new rate applies from a date; payments already registered are not touched.</summary>
    public async Task ChangeRateAsync(int id, decimal rate, DateOnly from, string? note)
    {
        var certificate = await ActiveAsync(id);
        ValidateRateChange(certificate, rate, from);

        var existing = certificate.Rates.FirstOrDefault(r => r.EffectiveFrom == from);
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (existing is null)
        {
            await _rates.AddAsync(new CertificateRate { CertificateId = id, EffectiveFrom = from, AnnualRate = rate, Note = text });
        }
        else
        {
            existing.AnnualRate = rate;
            existing.Note = text;
            await _rates.UpdateAsync(existing);
        }

        if (certificate.RateNeedsConfirmation)
        {
            certificate.RateNeedsConfirmation = false;
            await _certificates.UpdateAsync(certificate);
        }
    }

    private static void ValidateRateChange(Certificate certificate, decimal rate, DateOnly from)
    {
        ValidateRate(rate);
        var last = CertificateCalculator.LastCut(certificate);
        var earliest = last > certificate.OpeningDate ? last : certificate.OpeningDate;
        if (from < earliest)
            throw new ArgumentException($"La tasa nueva no puede aplicar antes del {earliest:d}.");
        if (from >= certificate.MaturityDate)
            throw new ArgumentException("La tasa nueva debe aplicar antes del vencimiento.");
    }

    /// <summary>From the next payment on.</summary>
    public async Task ChangePayoutAsync(int id, InterestPayoutMode mode, int? payoutAccountId)
    {
        var certificate = await ActiveAsync(id);
        var account = await _accounts.GetByIdAsync(certificate.AccountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        if (mode == InterestPayoutMode.PayToAccount)
            await PayoutAccountAsync(payoutAccountId, account.Currency);

        certificate.PayoutMode = mode;
        certificate.PayoutAccountId = mode == InterestPayoutMode.PayToAccount ? payoutAccountId : null;
        await _certificates.UpdateAsync(certificate);
    }

    // ---------- End of the term ----------

    public async Task RenewAsync(int id, int termMonths, decimal rate)
    {
        var certificate = await OpenAsync(id);
        if (certificate.Status != CertificateStatus.Matured)
            throw new InvalidOperationException("Solo se renueva un certificado vencido.");
        if (termMonths is < 1 or > 120)
            throw new ArgumentException("El plazo va de 1 a 120 meses.");
        ValidateRate(rate);

        var tables = await _reference.LoadAsync();
        var maturity = CertificateCalculator.SuggestedMaturity(certificate.MaturityDate, termMonths, certificate.AdjustToBusinessDay, tables);
        await _interest.RenewAsync(certificate, termMonths, rate, maturity, confirmRate: false);
        await _interest.ProcessDueAsync();
    }

    public async Task LiquidateAsync(int id, int toAccountId, DateOnly date)
    {
        var certificate = await OpenAsync(id);
        if (certificate.Status != CertificateStatus.Matured)
            throw new InvalidOperationException("Solo se retira un certificado vencido. Antes del vencimiento, cancélalo.");
        if (date < certificate.MaturityDate || date > Today)
            throw new ArgumentException("La fecha va desde el vencimiento hasta hoy.");

        await CloseAsync(certificate, toAccountId, date, CertificateStatus.Liquidated);
    }

    /// <param name="interestPaid">Gross interest the bank paid for the period in course.</param>
    public async Task CancelEarlyAsync(int id, DateOnly date, decimal interestPaid, decimal penalty, int toAccountId)
    {
        var certificate = await ActiveAsync(id);
        var last = CertificateCalculator.LastCut(certificate);
        if (date < last || date > Today || date >= certificate.MaturityDate)
            throw new ArgumentException($"La fecha va desde el {last:d} hasta hoy, antes del vencimiento.");
        if (interestPaid < 0 || penalty < 0)
            throw new ArgumentException("El interés y la penalidad no pueden ser negativos.");
        if (interestPaid > 0 && date == last)
            throw new ArgumentException("Ese día ya tiene su pago de intereses.");

        var account = await _accounts.GetByIdAsync(certificate.AccountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        await ActiveBankOrCashAsync(toAccountId, account.Currency);

        var tables = await _reference.LoadAsync();
        var withholdingRate = certificate.WithholdingApplies ? tables.WithholdingOn(date) : 0m;
        var withholding = Math.Round(interestPaid * withholdingRate, 2, MidpointRounding.AwayFromZero);
        var balance = await _balances.GetBalanceAsync(account.Id, date);
        if (penalty > balance + interestPaid - withholding)
            throw new ArgumentException("La penalidad no puede ser mayor que el saldo.");

        if (interestPaid > 0)
        {
            // It goes into the certificate so that it leaves with the rest.
            certificate.PayoutMode = InterestPayoutMode.Reinvest;
            await _interest.RecordAsync(certificate, new CertificatePeriod
            {
                PeriodStart = last,
                PaymentDate = date,
                Days = date.DayNumber - last.DayNumber,
                PrincipalBase = CertificateCalculator.CurrentPrincipal(certificate),
                AppliedRate = CertificateCalculator.RateOn(certificate, date),
                Gross = interestPaid,
                WithholdingRate = withholdingRate,
                Withholding = withholding
            });
        }

        if (penalty > 0)
        {
            var category = await _cards.FinancialCostsCategoryAsync();
            await _expenses.AddAsync(new Expense
            {
                Name = $"Penalidad por cancelar {account.Name}",
                Amount = penalty,
                Currency = account.Currency,
                AmountInBase = await _currency.ConvertToBaseAsync(penalty, account.Currency, date),
                ExchangeRateUsed = await _currency.GetRateAsync(account.Currency, date),
                Date = date,
                CategoryId = category.Id,
                PaymentMethod = PaymentMethod.BankAccount,
                AccountId = account.Id
            });
        }

        await CloseAsync(certificate, toAccountId, date, CertificateStatus.CancelledEarly);
    }

    private async Task CloseAsync(Certificate certificate, int toAccountId, DateOnly date, CertificateStatus status)
    {
        var account = await _accounts.GetByIdAsync(certificate.AccountId) ?? throw new InvalidOperationException("La cuenta no existe.");
        var to = await ActiveBankOrCashAsync(toAccountId, account.Currency);
        if (date < to.OpeningDate)
            throw new ArgumentException($"La cuenta «{to.Name}» empieza el {to.OpeningDate:d}.");

        var balance = await _balances.GetBalanceAsync(account.Id, date);
        if (balance > 0)
        {
            await _transfers.AddAsync(new Transfer
            {
                FromAccountId = account.Id, ToAccountId = toAccountId, AmountFrom = balance, AmountTo = balance, Date = date,
                Description = status == CertificateStatus.Liquidated ? "Liquidación de certificado" : "Cancelación de certificado"
            });
        }

        certificate.Status = status;
        certificate.ClosedDate = date;
        await _certificates.UpdateAsync(certificate);
        account.IsActive = false;
        await _accounts.UpdateAsync(account);
    }

    /// <summary>Only a certificate without payments: it was registered by mistake.</summary>
    public async Task DeleteAsync(int id)
    {
        var certificate = await OpenAsync(id);
        var terms = await _certificates.ListAsync(c => c.AccountId == certificate.AccountId);
        if (certificate.Payments.Count > 0 || terms.Count > 1)
            throw new InvalidOperationException("El certificado ya tiene pagos o renovaciones y no se puede eliminar.");

        var accountId = certificate.AccountId;
        foreach (var transfer in await _transfers.ListAsync(t => t.ToAccountId == accountId || t.FromAccountId == accountId))
            await _transfers.DeleteAsync(transfer);
        foreach (var rate in certificate.Rates.ToList())
            await _rates.DeleteAsync(rate);
        await _certificates.DeleteAsync(certificate);
        if (await _accounts.GetByIdAsync(accountId) is { } account)
            await _accounts.DeleteAsync(account);
    }

    // ---------- Other screens ----------

    public async Task<List<CertificateNoticeDto>> GetNoticesAsync()
    {
        var result = new List<CertificateNoticeDto>();
        foreach (var c in await ListAsync())
        {
            CertificateNoticeDto Notice(CertificateNoticeKind kind, DateOnly date, decimal amount = 0m) => new()
            {
                Kind = kind, AccountId = c.AccountId, Name = c.Name, Date = date, Amount = amount, Rate = c.AnnualRate, Currency = c.Currency
            };

            if (c.Status == CertificateStatus.Matured)
                result.Add(Notice(CertificateNoticeKind.Matured, c.MaturityDate, c.Balance));
            if (c.RateNeedsConfirmation)
                result.Add(Notice(CertificateNoticeKind.ConfirmRate, c.OpeningDate));
            if (c.Status != CertificateStatus.Active)
                continue;
            if (c.DaysToMaturity <= MaturityNoticeDays)
                result.Add(Notice(CertificateNoticeKind.MaturesSoon, c.MaturityDate, c.ProjectedBalance));
            if (c.NextPaymentDate is { } next && next <= Today.AddDays(InterestNoticeDays))
                result.Add(Notice(CertificateNoticeKind.InterestSoon, next, c.NextPaymentNet));
        }

        return result.OrderBy(n => n.Date).ToList();
    }

    /// <summary>Net interest paid to accounts, and what comes back at maturities without automatic renewal.</summary>
    public async Task<List<CertificateCashDto>> GetExpectedCashAsync(DateOnly from, DateOnly to)
    {
        var result = new List<CertificateCashDto>();
        foreach (var c in await ListAsync())
        {
            if (c.PayoutMode == InterestPayoutMode.PayToAccount)
            {
                result.AddRange(c.Projection.Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
                    .Select(p => new CertificateCashDto { Date = p.PaymentDate, Amount = p.Net, Currency = c.Currency, AccountId = c.PayoutAccountId }));
            }

            if (c.Status == CertificateStatus.Active && !c.AutoRenew && c.MaturityDate >= from && c.MaturityDate <= to)
                result.Add(new CertificateCashDto { Date = c.MaturityDate, Amount = c.ProjectedBalance, Currency = c.Currency });
        }

        return result;
    }

    /// <summary>Interest of a year by certificate and month.</summary>
    public async Task<List<CertificateYieldDto>> GetYieldsAsync(int year)
    {
        var all = await _interest.LoadAsync();
        if (all.Count == 0)
            return new List<CertificateYieldDto>();

        var current = (await ListAsync()).ToDictionary(c => c.AccountId);
        return all.SelectMany(c => c.Payments.Select(p => (c.AccountId, Payment: p)))
            .Where(x => x.Payment.PaymentDate.Year == year)
            .GroupBy(x => (x.AccountId, x.Payment.PaymentDate.Month))
            .Select(g => new CertificateYieldDto
            {
                Name = current[g.Key.AccountId].Name,
                Month = g.Key.Month,
                Currency = current[g.Key.AccountId].Currency,
                Gross = g.Sum(x => x.Payment.GrossInterest),
                Withholding = g.Sum(x => x.Payment.Withholding),
                Net = g.Sum(x => x.Payment.NetInterest),
                AnnualizedNetReturn = current[g.Key.AccountId].AnnualizedNetReturn
            })
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Month)
            .ToList();
    }

    // ---------- Helpers ----------

    private async Task<Certificate> OpenAsync(int id)
    {
        await _interest.ProcessDueAsync();
        var certificate = (await _interest.LoadAsync()).FirstOrDefault(c => c.Id == id)
            ?? throw new InvalidOperationException("El certificado no existe.");
        if (certificate.Status is not (CertificateStatus.Active or CertificateStatus.Matured))
            throw new InvalidOperationException("Ese certificado ya está cerrado.");
        return certificate;
    }

    private async Task<Certificate> ActiveAsync(int id)
    {
        var certificate = await OpenAsync(id);
        return certificate.Status == CertificateStatus.Active
            ? certificate
            : throw new InvalidOperationException("El certificado ya venció: renuévalo o retíralo.");
    }

    private async Task<Account> ActiveBankOrCashAsync(int id, Currency currency)
    {
        var account = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        if (!account.IsActive || account.AccountType == AccountType.Certificate)
            throw new InvalidOperationException("Elige una cuenta activa que no sea un certificado.");
        if (account.Currency != currency)
            throw new InvalidOperationException($"La cuenta debe estar en {currency}, la moneda del certificado.");
        return account;
    }

    private async Task PayoutAccountAsync(int? id, Currency currency)
    {
        var account = await ActiveBankOrCashAsync(id ?? throw new ArgumentException("Elige la cuenta donde se pagan los intereses."), currency);
        if (account.AccountType != AccountType.Bank)
            throw new InvalidOperationException("Los intereses se pagan a una cuenta de banco.");
    }

    private static void ValidateRate(decimal rate)
    {
        if (rate <= 0 || rate >= 100)
            throw new ArgumentException("La tasa anual debe ser mayor que 0 y menor que 100.");
    }

    private static void ValidateEffective(decimal? rate)
    {
        if (rate is { } value)
            ValidateRate(value);
    }

    private async Task<string> ValidateNameAsync(string? value, int? currentId)
    {
        var name = value?.Trim() ?? string.Empty;
        if (name.Length == 0)
            throw new ArgumentException("El nombre es obligatorio.");
        if (name.Length > 100)
            throw new ArgumentException("El nombre no puede superar 100 caracteres.");
        if ((await _accounts.ListAsync(a => a.Id != currentId))
            .Any(a => string.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException("Ya tienes una cuenta con ese nombre.");
        return name;
    }
}
