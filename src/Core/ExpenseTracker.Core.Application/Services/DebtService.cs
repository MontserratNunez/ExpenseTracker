using ExpenseTracker.Core.Application.DTOs.Debts;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;

namespace ExpenseTracker.Core.Application.Services;

/// <summary>Loans and mortgages. Every payment leaves from an account and is split into interest, other charges and principal.</summary>
public class DebtService
{
    private const int MaxRowsWhenNeverPaidOff = 120;

    private readonly IDebtRepository _debts;
    private readonly IRepository<Account> _accounts;
    private readonly CurrencyService _currency;
    private readonly IDateProvider _dateProvider;

    public DebtService(IDebtRepository debts, IRepository<Account> accounts, CurrencyService currency, IDateProvider dateProvider)
    {
        _debts = debts;
        _accounts = accounts;
        _currency = currency;
        _dateProvider = dateProvider;
    }

    // ---------- Debts ----------

    /// <summary>Summary of every debt: balance, % paid, installment, next payment and estimated payoff.</summary>
    public async Task<List<DebtDto>> GetSummaryAsync()
    {
        var debts = await _debts.GetAllWithPaymentsAsync();
        var converter = await _currency.GetConverterAsync();
        var today = _dateProvider.Today;

        return debts
            .OrderBy(d => d.IsClosed)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => ToDto(d, today, converter))
            .ToList();
    }

    public async Task<DebtDetailDto> GetDetailAsync(int id)
        => await BuildDetailAsync(await GetWithPaymentsOrThrowAsync(id));

    /// <summary>Same as <see cref="GetDetailAsync"/>, but returns null when the debt does not exist (or is not yours).</summary>
    public async Task<DebtDetailDto?> TryGetDetailAsync(int id)
    {
        var debt = await _debts.GetWithPaymentsAsync(id);
        return debt is null ? null : await BuildDetailAsync(debt);
    }

    private async Task<DebtDetailDto> BuildDetailAsync(Debt debt)
    {
        var converter = await _currency.GetConverterAsync();

        return new DebtDetailDto
        {
            Debt = ToDto(debt, _dateProvider.Today, converter),
            Payments = debt.Payments
                .OrderByDescending(p => p.Date).ThenByDescending(p => p.Id)
                .Select(ToDto)
                .ToList()
        };
    }

    public async Task<DebtDto> CreateAsync(DebtInput input)
    {
        Validate(input);

        var debt = new Debt();
        Apply(debt, input);
        debt.IsClosed = debt.GetRemainingBalance() <= 0;
        await _debts.AddAsync(debt);

        return ToDto(debt, _dateProvider.Today, await _currency.GetConverterAsync());
    }

    public async Task<DebtDto> UpdateAsync(int id, DebtInput input)
    {
        Validate(input);

        var debt = await GetWithPaymentsOrThrowAsync(id);
        Apply(debt, input);
        debt.IsClosed = debt.GetRemainingBalance() <= 0;
        await _debts.UpdateAsync(debt);

        return ToDto(debt, _dateProvider.Today, await _currency.GetConverterAsync());
    }

    /// <summary>Deletes the debt and, in cascade, all its payments.</summary>
    public async Task DeleteAsync(int id)
    {
        var debt = await _debts.GetByIdAsync(id) ?? throw new InvalidOperationException("La deuda no existe.");
        await _debts.DeleteAsync(debt);
    }

    // ---------- Payments ----------

    /// <summary>
    /// Registers a payment from an account. An installment is split into interest, other charges and principal (rule 5.4):
    /// calculated, unless the user gives what the bank says. An extra payment goes entirely to the principal.
    /// </summary>
    public async Task<DebtPaymentDto> RegisterPaymentAsync(int debtId, DebtPaymentInput input)
    {
        if (!Enum.IsDefined(input.Kind))
            throw new ArgumentException("El tipo de pago no es válido.");
        if (input.Amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (input.Date == default)
            throw new ArgumentException("La fecha es obligatoria.");
        if (input.Date > _dateProvider.Today)
            throw new ArgumentException("La fecha no puede ser futura.");

        var debt = await GetWithPaymentsOrThrowAsync(debtId);
        if (debt.IsClosed)
            throw new InvalidOperationException("La deuda ya está saldada.");

        var account = await ResolveAccountAsync(input.FromAccountId, debt, input.Date);
        var balance = debt.GetRemainingBalance();
        var (interest, principal, other) = Split(input, debt, balance);

        var payment = new DebtPayment
        {
            DebtId = debt.Id,
            Kind = input.Kind,
            FromAccountId = account.Id,
            Amount = input.Amount,
            Date = input.Date,
            InterestPortion = interest,
            PrincipalPortion = principal,
            OtherCharges = other,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()
        };
        await _debts.AddPaymentAsync(payment);

        if (balance - principal <= 0)
        {
            debt.IsClosed = true;
            await _debts.UpdateAsync(debt);
        }

        return ToDto(payment);
    }

    /// <summary>
    /// Corrects the split of an installment to what the bank's statement says. The principal is what is left of the
    /// amount, so the balance of the debt is recalculated.
    /// </summary>
    public async Task<DebtPaymentDto> UpdatePaymentSplitAsync(int debtId, int paymentId, DebtPaymentSplitInput input)
    {
        var debt = await GetWithPaymentsOrThrowAsync(debtId);
        var payment = debt.Payments.FirstOrDefault(p => p.Id == paymentId)
            ?? throw new InvalidOperationException("El pago no existe.");
        if (payment.Kind != DebtPaymentKind.Installment)
            throw new InvalidOperationException("Un abono a capital no tiene intereses que dividir.");
        if (input.InterestPortion < 0 || input.OtherCharges < 0)
            throw new ArgumentException("El interés y los cargos no pueden ser negativos.");

        var principal = payment.Amount - input.InterestPortion - input.OtherCharges;
        if (principal < 0)
            throw new ArgumentException("El interés y los cargos no pueden superar el monto del pago.");

        var balanceWithoutIt = debt.GetRemainingBalance() + payment.PrincipalPortion;
        if (principal > balanceWithoutIt)
            throw new InvalidOperationException("El capital no puede superar el saldo pendiente.");

        payment.InterestPortion = input.InterestPortion;
        payment.OtherCharges = input.OtherCharges;
        payment.PrincipalPortion = principal;
        await _debts.UpdatePaymentAsync(payment);

        var shouldBeClosed = balanceWithoutIt - principal <= 0;
        if (debt.IsClosed != shouldBeClosed)
        {
            debt.IsClosed = shouldBeClosed;
            await _debts.UpdateAsync(debt);
        }

        return ToDto(payment);
    }

    /// <summary>What an extra payment to the principal would do: how many months earlier the debt ends and how much interest it saves.</summary>
    public async Task<ExtraPrincipalPreviewDto> PreviewExtraPrincipalAsync(int debtId, decimal amount)
    {
        var debt = await GetWithPaymentsOrThrowAsync(debtId);
        var balance = debt.GetRemainingBalance();
        if (amount <= 0)
            throw new ArgumentException("El monto debe ser mayor que cero.");
        if (amount > balance)
            throw new InvalidOperationException("El abono no puede superar el saldo pendiente.");

        var today = _dateProvider.Today;
        var now = AmortizationCalculator.ForDebt(debt, today);
        var after = AmortizationCalculator.ForDebt(debt, today, balanceOverride: balance - amount);

        var preview = new ExtraPrincipalPreviewDto { NewPayoffDate = after.PayoffDate };
        if (now.PaysOff && after.PaysOff)
        {
            preview.MonthsSaved = now.Rows.Count - after.Rows.Count;
            preview.InterestSaved = now.Rows.Sum(r => r.Interest) - after.Rows.Sum(r => r.Interest);
        }

        return preview;
    }

    /// <summary>Removes a payment; the balance is recalculated and a settled debt is reopened if needed.</summary>
    public async Task DeletePaymentAsync(int debtId, int paymentId)
    {
        var debt = await GetWithPaymentsOrThrowAsync(debtId);
        var payment = debt.Payments.FirstOrDefault(p => p.Id == paymentId)
            ?? throw new InvalidOperationException("El pago no existe.");

        var balanceAfterDelete = debt.GetRemainingBalance() + payment.PrincipalPortion;
        await _debts.DeletePaymentAsync(paymentId);

        var shouldBeClosed = balanceAfterDelete <= 0;
        if (debt.IsClosed != shouldBeClosed)
        {
            debt.IsClosed = shouldBeClosed;
            await _debts.UpdateAsync(debt);
        }
    }

    // ---------- Amortization ----------

    /// <summary>Projected installments from now until the balance reaches 0.</summary>
    public async Task<AmortizationDto> GetAmortizationAsync(int debtId)
    {
        var debt = await GetWithPaymentsOrThrowAsync(debtId);
        var schedule = AmortizationCalculator.ForDebt(debt, _dateProvider.Today);

        var truncated = !schedule.PaysOff && schedule.Rows.Count > MaxRowsWhenNeverPaidOff;
        return new AmortizationDto
        {
            Rows = truncated ? schedule.Rows.Take(MaxRowsWhenNeverPaidOff).ToList() : schedule.Rows,
            PaysOff = schedule.PaysOff,
            Truncated = truncated
        };
    }

    // ---------- Helpers ----------

    private async Task<Debt> GetWithPaymentsOrThrowAsync(int id)
        => await _debts.GetWithPaymentsAsync(id) ?? throw new InvalidOperationException("La deuda no existe.");

    /// <summary>The account the payment leaves from: active, in the currency of the debt and already open on that date.</summary>
    private async Task<Account> ResolveAccountAsync(int? accountId, Debt debt, DateOnly date)
    {
        if (accountId is not { } id)
            throw new InvalidOperationException("Elige desde qué cuenta pagas.");

        var account = await _accounts.GetByIdAsync(id) ?? throw new InvalidOperationException("La cuenta no existe.");
        if (!account.IsActive)
            throw new InvalidOperationException($"La cuenta «{account.Name}» está desactivada.");
        if (account.Currency != debt.Currency)
            throw new InvalidOperationException($"La deuda es en {debt.Currency}: paga desde una cuenta en {debt.Currency}.");
        if (date < account.OpeningDate)
            throw new InvalidOperationException($"La cuenta «{account.Name}» empieza el {account.OpeningDate:d}: no puede tener pagos anteriores.");

        return account;
    }

    /// <summary>Interest, principal and other charges of a payment. The three always add up to the amount.</summary>
    private static (decimal Interest, decimal Principal, decimal Other) Split(DebtPaymentInput input, Debt debt, decimal balance)
    {
        if (input.Kind == DebtPaymentKind.ExtraPrincipal)
        {
            if (input.Amount > balance)
                throw new InvalidOperationException("El abono no puede superar el saldo pendiente.");

            return (0m, input.Amount, 0m);
        }

        var other = input.OtherCharges;
        if (other < 0 || input.InterestPortion < 0)
            throw new ArgumentException("El interés y los cargos no pueden ser negativos.");
        if (other > input.Amount)
            throw new ArgumentException("Los cargos no pueden superar el monto del pago.");

        var interest = input.InterestPortion
            ?? Math.Min(input.Amount - other, AmortizationCalculator.MonthlyInterest(balance, debt.AnnualInterestRate));
        var principal = input.Amount - interest - other;
        if (principal < 0)
            throw new ArgumentException("El interés y los cargos no pueden superar el monto del pago.");
        if (principal > balance)
            throw new InvalidOperationException("El pago no puede superar el saldo pendiente más los intereses.");

        return (interest, principal, other);
    }

    private void Validate(DebtInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException("El nombre es obligatorio.");
        if (!Enum.IsDefined(input.DebtType) || !Enum.IsDefined(input.Currency))
            throw new ArgumentException("El tipo de deuda o la moneda no son válidos.");
        if (input.OriginalAmount <= 0)
            throw new ArgumentException("El monto original debe ser mayor que cero.");
        if (input.InitialPaidAmount < 0)
            throw new ArgumentException("El monto pagado no puede ser negativo.");
        if (input.InitialPaidAmount >= input.OriginalAmount)
            throw new ArgumentException("El monto ya pagado debe ser menor que el monto original.");
        if (input.AnnualInterestRate < 0 || input.AnnualInterestRate > 100)
            throw new ArgumentException("La tasa anual debe estar entre 0 y 100.");
        if (input.PaymentDay < 1 || input.PaymentDay > 28)
            throw new ArgumentException("El día de pago debe estar entre 1 y 28.");
        if (input.MonthlyPayment < 0)
            throw new ArgumentException("La cuota no puede ser negativa.");
        if (input.TermMonths is < 1)
            throw new ArgumentException("El plazo debe ser de al menos 1 mes.");
        if (input.MonthlyPayment <= 0 && input.TermMonths is null)
            throw new ArgumentException("Indique la cuota mensual o el plazo en meses.");
    }

    private void Apply(Debt debt, DebtInput input)
    {
        debt.Name = input.Name.Trim();
        debt.DebtType = input.DebtType;
        debt.Currency = input.Currency;
        debt.OriginalAmount = input.OriginalAmount;
        debt.AnnualInterestRate = input.AnnualInterestRate;
        debt.InitialPaidAmount = input.InitialPaidAmount;
        debt.PaymentDay = input.PaymentDay;
        debt.StartDate = input.StartDate;
        debt.TermMonths = input.TermMonths;

        // With a term and no installment, the installment is calculated on the remaining balance.
        if (input.MonthlyPayment > 0)
        {
            debt.MonthlyPayment = input.MonthlyPayment;
        }
        else
        {
            var remaining = input.OriginalAmount - input.InitialPaidAmount;
            var today = _dateProvider.Today;
            var elapsed = Math.Max(0, (today.Year - input.StartDate.Year) * 12 + today.Month - input.StartDate.Month);
            var monthsLeft = Math.Max(1, input.TermMonths!.Value - elapsed);
            debt.MonthlyPayment = AmortizationCalculator.CalculateInstallment(remaining, input.AnnualInterestRate, monthsLeft);
        }
    }

    private static DebtDto ToDto(Debt d, DateOnly today, CurrencyConverter converter)
    {
        var balance = d.GetRemainingBalance();
        var schedule = AmortizationCalculator.ForDebt(d, today);
        var interestDue = AmortizationCalculator.MonthlyInterest(balance, d.AnnualInterestRate);

        return new DebtDto
        {
            Id = d.Id,
            Name = d.Name,
            DebtType = d.DebtType,
            Currency = d.Currency,
            OriginalAmount = d.OriginalAmount,
            AnnualInterestRate = d.AnnualInterestRate,
            InitialPaidAmount = d.InitialPaidAmount,
            MonthlyPayment = d.MonthlyPayment,
            PaymentDay = d.PaymentDay,
            StartDate = d.StartDate,
            TermMonths = d.TermMonths,
            IsClosed = d.IsClosed,
            RemainingBalance = balance,
            RemainingBalanceInBase = converter.ToBase(Math.Max(balance, 0m), d.Currency, today),
            PaidAmount = d.OriginalAmount - balance,
            PaidPercent = d.OriginalAmount > 0 ? Math.Round((d.OriginalAmount - balance) / d.OriginalAmount * 100m, 2) : 0m,
            NextPaymentDate = schedule.Rows.Count > 0 ? schedule.Rows[0].Date : null,
            EstimatedPayoffDate = schedule.PayoffDate,
            SuggestedPayment = d.IsClosed ? 0m : Math.Min(d.MonthlyPayment, balance + interestDue),
            InterestPaid = d.Payments.Sum(p => p.InterestPortion),
            OtherChargesPaid = d.Payments.Sum(p => p.OtherCharges),
            InterestRemaining = d.IsClosed ? 0m : schedule.PaysOff ? schedule.Rows.Sum(r => r.Interest) : null
        };
    }

    private static DebtPaymentDto ToDto(DebtPayment p) => new()
    {
        Id = p.Id,
        Kind = p.Kind,
        FromAccountId = p.FromAccountId,
        Amount = p.Amount,
        Date = p.Date,
        InterestPortion = p.InterestPortion,
        PrincipalPortion = p.PrincipalPortion,
        OtherCharges = p.OtherCharges,
        Notes = p.Notes
    };
}
