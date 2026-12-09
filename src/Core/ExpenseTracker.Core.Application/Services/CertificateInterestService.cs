using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>
/// Registers the interest payments whose date arrived (once per date) and what happens at the maturity.
/// Each payment is also an income of the account that received it.
/// </summary>
public class CertificateInterestService
{
    private readonly IRepository<Certificate> _certificates;
    private readonly IRepository<CertificateRate> _rates;
    private readonly IRepository<CertificateInterestPayment> _payments;
    private readonly IRepository<Account> _accounts;
    private readonly IRepository<Income> _incomes;
    private readonly ICertificateReferenceProvider _reference;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public CertificateInterestService(
        IRepository<Certificate> certificates,
        IRepository<CertificateRate> rates,
        IRepository<CertificateInterestPayment> payments,
        IRepository<Account> accounts,
        IRepository<Income> incomes,
        ICertificateReferenceProvider reference,
        CurrencyService currency,
        IDateProvider dateProvider)
    {
        _certificates = certificates;
        _rates = rates;
        _payments = payments;
        _accounts = accounts;
        _incomes = incomes;
        _reference = reference;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    /// <summary>Every certificate with its rates and payments.</summary>
    public async Task<List<Certificate>> LoadAsync()
    {
        var certificates = await _certificates.ListAsync();
        if (certificates.Count == 0)
            return certificates;

        var rates = (await _rates.ListAsync()).ToLookup(r => r.CertificateId);
        var payments = (await _payments.ListAsync()).ToLookup(p => p.CertificateId);
        foreach (var certificate in certificates)
        {
            certificate.Rates = rates[certificate.Id].OrderBy(r => r.EffectiveFrom).ToList();
            certificate.Payments = payments[certificate.Id].OrderBy(p => p.PaymentDate).ToList();
        }

        return certificates;
    }

    /// <summary>Returns how many payments were registered. Running it again registers nothing twice.</summary>
    public async Task<int> ProcessDueAsync()
    {
        var active = (await LoadAsync()).Where(c => c.Status == CertificateStatus.Active).ToList();
        if (active.Count == 0)
            return 0;

        var tables = await _reference.LoadAsync();
        var today = _dateProvider.Today;
        var created = 0;
        foreach (var first in active)
        {
            Certificate? certificate = first;
            try
            {
                // An automatic renewal creates the next term, which may have due payments too.
                while (certificate is not null)
                {
                    foreach (var period in CertificateCalculator.Project(certificate, tables).Where(p => p.PaymentDate <= today))
                    {
                        var payment = await RecordAsync(certificate, period);
                        if (certificate.Payments.All(p => p.Id != payment.Id))
                            certificate.Payments.Add(payment);
                        created++;
                    }

                    certificate = await MatureAsync(certificate, tables);
                }
            }
            catch (InvalidOperationException)
            {
                // A missing exchange rate, for example: this one waits, the others go on.
            }
        }

        return created;
    }

    private async Task<Certificate?> MatureAsync(Certificate certificate, CertificateTables tables)
    {
        if (_dateProvider.Today < certificate.MaturityDate || CertificateCalculator.LastCut(certificate) < certificate.MaturityDate)
            return null;

        if (!certificate.AutoRenew)
        {
            certificate.Status = CertificateStatus.Matured;
            await _certificates.UpdateAsync(certificate);
            return null;
        }

        var rate = CertificateCalculator.RateOn(certificate, certificate.MaturityDate);
        var maturity = CertificateCalculator.SuggestedMaturity(
            certificate.MaturityDate, certificate.TermMonths, certificate.AdjustToBusinessDay, tables);
        return await RenewAsync(certificate, certificate.TermMonths, rate, maturity, confirmRate: true);
    }

    /// <summary>A new term on the same account, from the maturity, with what the old one ended with.</summary>
    public async Task<Certificate> RenewAsync(Certificate old, int termMonths, decimal rate, DateOnly maturity, bool confirmRate)
    {
        var next = new Certificate
        {
            AccountId = old.AccountId,
            Institution = old.Institution,
            InitialAmount = CertificateCalculator.CurrentPrincipal(old),
            TermMonths = termMonths,
            OpeningDate = old.MaturityDate,
            MaturityDate = maturity,
            PaymentFrequency = old.PaymentFrequency,
            PayoutMode = old.PayoutMode,
            PayoutAccountId = old.PayoutAccountId,
            DayCountBasis = old.DayCountBasis,
            AdjustToBusinessDay = old.AdjustToBusinessDay,
            WithholdingApplies = old.WithholdingApplies,
            AutoRenew = old.AutoRenew,
            RateNeedsConfirmation = confirmRate,
            RenewedFromCertificateId = old.Id
        };

        old.Status = CertificateStatus.Renewed;
        old.ClosedDate = old.MaturityDate;
        await _certificates.UpdateAsync(old);
        await _certificates.AddAsync(next);

        var first = new CertificateRate { CertificateId = next.Id, EffectiveFrom = next.OpeningDate, AnnualRate = rate };
        await _rates.AddAsync(first);
        next.Rates = new List<CertificateRate> { first };
        next.Payments = new List<CertificateInterestPayment>();
        return next;
    }

    /// <summary>One payment and the income it is.</summary>
    public async Task<CertificateInterestPayment> RecordAsync(Certificate certificate, CertificatePeriod period)
    {
        var paid = certificate.PayoutMode == InterestPayoutMode.PayToAccount;
        var account = await _accounts.GetByIdAsync(paid ? certificate.PayoutAccountId!.Value : certificate.AccountId)
            ?? throw new InvalidOperationException("La cuenta donde se pagan los intereses no existe.");

        Income? income = null;
        // Money from before the account starts is already in its opening balance.
        if (period.PaymentDate >= account.OpeningDate && period.Net > 0)
        {
            income = new Income
            {
                Description = paid ? "Interés de certificado" : "Interés reinvertido",
                Currency = account.Currency,
                Date = period.PaymentDate,
                AccountId = account.Id,
                IncomeKind = IncomeKind.Interest,
                IncludeInBudget = paid,
                DeductionMode = IncomeDeductionMode.Calculated
            };
            await SetAmountsAsync(income, period.Gross, period.Withholding);
            await _incomes.AddAsync(income);
        }

        var payment = new CertificateInterestPayment
        {
            CertificateId = certificate.Id,
            PeriodStart = period.PeriodStart,
            PaymentDate = period.PaymentDate,
            Days = period.Days,
            PrincipalBase = period.PrincipalBase,
            AppliedRate = period.AppliedRate,
            GrossInterest = period.Gross,
            WithholdingRate = period.WithholdingRate,
            Withholding = period.Withholding,
            NetInterest = period.Net,
            PayoutMode = certificate.PayoutMode,
            IncomeId = income?.Id
        };

        try
        {
            await _payments.AddAsync(payment);
        }
        catch (Exception) when (income is not null)
        {
            // Another session registered that date first (unique index): the income would be a duplicate.
            await _incomes.DeleteAsync(income);
            throw new InvalidOperationException("Ese pago de intereses ya estaba registrado.");
        }

        return payment;
    }

    /// <summary>Makes a payment match the statement of the bank and recalculates the ones after it.</summary>
    public async Task AdjustPaymentAsync(int paymentId, decimal gross, decimal withholding)
    {
        if (gross < 0 || withholding < 0 || withholding > gross)
            throw new ArgumentException("El interés y la retención no pueden ser negativos, ni la retención mayor que el interés.");

        var found = await _payments.GetByIdAsync(paymentId) ?? throw new InvalidOperationException("El pago no existe.");
        var certificate = (await LoadAsync()).First(c => c.Id == found.CertificateId);
        if (certificate.Status is not (CertificateStatus.Active or CertificateStatus.Matured))
            throw new InvalidOperationException("Ese plazo ya está cerrado: sus pagos no se pueden cambiar.");

        var tables = await _reference.LoadAsync();
        var principal = certificate.StartPrincipal;
        var mode = certificate.PayoutMode;
        var changed = false;
        foreach (var payment in certificate.Payments.OrderBy(p => p.PaymentDate).ToList())
        {
            if (payment.Id == paymentId)
            {
                changed = true;
                payment.GrossInterest = gross;
                payment.Withholding = withholding;
                payment.IsAdjusted = true;
                await SaveAsync(payment, principal);
            }
            else if (changed)
            {
                // Payments already adjusted to the bank keep their amounts.
                if (!payment.IsAdjusted)
                {
                    certificate.PayoutMode = payment.PayoutMode;
                    var period = CertificateCalculator.Period(certificate, principal, payment.PeriodStart, payment.PaymentDate, tables);
                    payment.GrossInterest = period.Gross;
                    payment.Withholding = period.Withholding;
                    certificate.PayoutMode = mode;
                }

                await SaveAsync(payment, principal);
            }

            if (payment.PayoutMode == InterestPayoutMode.Reinvest)
                principal += payment.NetInterest;
        }
    }

    private async Task SaveAsync(CertificateInterestPayment payment, decimal principal)
    {
        payment.PrincipalBase = principal;
        payment.NetInterest = payment.GrossInterest - payment.Withholding;
        await _payments.UpdateAsync(payment);

        if (payment.IncomeId is { } id && await _incomes.GetByIdAsync(id) is { } income)
        {
            await SetAmountsAsync(income, payment.GrossInterest, payment.Withholding);
            await _incomes.UpdateAsync(income);
        }
    }

    private async Task SetAmountsAsync(Income income, decimal gross, decimal withholding)
    {
        income.GrossAmount = gross;
        income.IsrAmount = withholding;
        income.Amount = gross - withholding;
        income.AmountInBase = await _currency.ConvertToBaseAsync(income.Amount, income.Currency, income.Date);
        income.ExchangeRateUsed = await _currency.GetRateAsync(income.Currency, income.Date);
    }
}
