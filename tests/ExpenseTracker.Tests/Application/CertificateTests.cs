using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.Certificates;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 26: financial certificates.</summary>
public class CertificateTests
{
    private static readonly DateOnly Opening = new(2026, 11, 20);

    private readonly FakeRepository<Account> _accounts = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly FakeRepository<AccountAdjustment> _adjustments = new();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Expense> _expenses = new();
    private readonly FakeRepository<Certificate> _certificates = new();
    private readonly FakeRepository<CertificateRate> _certificateRates = new();
    private readonly FakeRepository<CertificateInterestPayment> _payments = new();
    private readonly FakeRepository<Category> _categories = new();
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 12, 4));
    private readonly Reference _reference = new();
    private readonly CertificateInterestService _interest;
    private readonly CertificateService _service;
    private readonly AccountBalanceService _balances;
    private readonly AccountMovementService _movements;
    private readonly IncomeService _income;

    public CertificateTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        var cardPayments = new FakeRepository<CreditCardPayment>();
        _balances = new AccountBalanceService(_accounts, _transfers, _adjustments, _incomes, _expenses, cardPayments, new FakeDebtRepository(), _dates);
        var cards = new CreditCardService(new FakeRepository<CreditCard>(), new FakeRepository<CreditCardBalance>(), cardPayments,
            _expenses, _accounts, _categories, currency, _dates);
        _interest = new CertificateInterestService(_certificates, _certificateRates, _payments, _accounts, _incomes, _reference, currency, _dates);
        _service = new CertificateService(_interest, _certificates, _certificateRates, _accounts, _transfers, _expenses,
            _balances, cards, _reference, currency, _dates);
        _movements = new AccountMovementService(_accounts, _transfers, _adjustments, _balances, _dates);
        _income = new IncomeService(new FakeIncomeSourceRepository(), _incomes, new FakeBudgetPlanRepository(), _accounts,
            new FakeRepository<SkippedOccurrence>(), currency, _dates);
    }

    private sealed class Reference : ICertificateReferenceProvider
    {
        public List<InterestWithholdingRate> Rates { get; } = new() { new() { Rate = 0.10m, EffectiveFrom = new DateOnly(2012, 11, 9) } };

        public Task<CertificateTables> LoadAsync() => Task.FromResult(new CertificateTables(Rates, new List<BankHoliday>()));
    }

    /// <summary>The certificate of the example, already held.</summary>
    private static CertificateInput Example() => new()
    {
        Name = "Certificado Banco X", InitialAmount = 50_000m, OpeningDate = Opening, TermMonths = 12, AnnualRate = 7.90m
    };

    private async Task<Account> BankAsync(string name = "Banco", decimal opening = 100_000m)
    {
        var account = new Account
        {
            Name = name, AccountType = AccountType.Bank, Purpose = AccountPurpose.Operating, Currency = Currency.DOP,
            OpeningBalance = opening, OpeningDate = new DateOnly(2026, 1, 1), IsActive = true
        };
        await _accounts.AddAsync(account);
        return account;
    }

    private async Task<CertificateDto> OpenAsync(CertificateInput? input = null)
    {
        var accountId = await _service.CreateAsync(input ?? Example());
        return (await _service.GetByAccountAsync(accountId))!;
    }

    private async Task<CertificateDto> AtAsync(CertificateDto certificate, DateOnly today)
    {
        _dates.Today = today;
        await _interest.ProcessDueAsync();
        return (await _service.GetByAccountAsync(certificate.AccountId))!;
    }

    [Fact]
    public async Task TheExample_ShowsWhatTheBankShows()
    {
        var c = await OpenAsync();

        Assert.Equal(153.61m, c.AccruedGross);
        Assert.Equal(138.25m, c.AccruedNet);
        Assert.Equal(0m, c.EarnedGross);
        Assert.Equal(new DateOnly(2026, 12, 21), c.NextPaymentDate);
        Assert.Equal(340.14m, c.NextPaymentGross);
        Assert.Equal(new DateOnly(2027, 11, 22), c.MaturityDate);
        Assert.Equal(353, c.DaysToMaturity);
        Assert.Equal(7.11m, c.EffectiveRate);
        Assert.Equal(50_000m, c.Balance);
    }

    [Fact]
    public async Task With365Days_TheAccruedInterestIsDifferent()
    {
        var input = Example();
        input.DayCountBasis = DayCountBasis.Actual365;

        Assert.Equal(151.51m, (await OpenAsync(input)).AccruedGross);
    }

    [Fact]
    public async Task TheProjection_MatchesTheTableOfTheDocument()
    {
        var c = await OpenAsync();

        Assert.Equal(12, c.Projection.Count);
        Assert.Equal(4_163.27m, c.Projection.Sum(p => p.Gross));
        Assert.Equal(416.33m, c.Projection.Sum(p => p.Withholding));
        Assert.Equal(3_746.94m, c.Projection.Sum(p => p.Net));
        Assert.Equal(53_746.94m, c.ProjectedBalance);
        Assert.Equal(new DateOnly(2027, 1, 20), c.Projection[1].PaymentDate);
        Assert.Equal(new DateOnly(2027, 2, 22), c.Projection[2].PaymentDate);
    }

    [Fact]
    public async Task EffectiveRate_OfTheBankExample() => Assert.Equal(9.00m, CertificateCalculator.EffectiveRate(10m, true, 0.10m));

    [Fact]
    public async Task Reinvested_GrowsTheBalance_ButIsNotIncomeOfTheMonth_AndIsNotDuplicated()
    {
        var c = await AtAsync(await OpenAsync(), new DateOnly(2026, 12, 21));
        await _interest.ProcessDueAsync();

        Assert.Equal(340.14m, c.EarnedGross);
        Assert.Equal(50_306.13m, c.Balance);
        Assert.Single(_payments.Items);
        Assert.Equal(0m, (await _income.GetMonthlyIncomeAsync(2026, 12)).Total);
        Assert.Equal(34.01m, await _income.GetInterestWithholdingAsync(2026, 12));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _income.DeleteAsync(_incomes.Items.Single().Id));
    }

    [Fact]
    public async Task PaidToAnAccount_IsIncomeOfTheMonth()
    {
        var bank = await BankAsync();
        var input = Example();
        input.PayoutMode = InterestPayoutMode.PayToAccount;
        input.PayoutAccountId = bank.Id;

        var c = await AtAsync(await OpenAsync(input), new DateOnly(2026, 12, 21));

        Assert.Equal(50_000m, c.Balance);
        Assert.Equal(100_306.13m, await _balances.GetBalanceAsync(bank.Id));
        Assert.Equal(306.13m, (await _income.GetMonthlyIncomeAsync(2026, 12)).Total);
    }

    [Fact]
    public async Task OpenedFromAnAccount_IsATransfer_AndItCannotBeMovedByHand()
    {
        var bank = await BankAsync();
        var input = Example();
        input.SourceAccountId = bank.Id;

        var c = await OpenAsync(input);

        Assert.Equal(50_000m, c.Balance);
        Assert.Equal(50_000m, await _balances.GetBalanceAsync(bank.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _movements.TransferAsync(
            new TransferInput { FromAccountId = c.AccountId, ToAccountId = bank.Id, AmountFrom = 1m, Date = _dates.Today }));
    }

    [Fact]
    public async Task AdjustingAPayment_RecalculatesTheLaterOnes()
    {
        var c = await AtAsync(await OpenAsync(), new DateOnly(2027, 1, 20));
        var first = _payments.Items.OrderBy(p => p.PaymentDate).First();

        await _interest.AdjustPaymentAsync(first.Id, 341m, 34.10m);

        var second = _payments.Items.OrderBy(p => p.PaymentDate).Last();
        Assert.Equal(50_306.90m, second.PrincipalBase);
        Assert.Equal(50_306.90m + second.NetInterest, (await _service.GetByAccountAsync(c.AccountId))!.Balance);
    }

    [Fact]
    public async Task ARateChange_SplitsThePeriod_AndNeverTouchesWhatWasPaid()
    {
        var c = await AtAsync(await OpenAsync(), new DateOnly(2026, 12, 21));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ChangeRateAsync(c.Id, 7m, new DateOnly(2026, 12, 20), null));

        await _service.ChangeRateAsync(c.Id, 7.40m, new DateOnly(2027, 1, 5), "Ajuste del banco");
        var after = (await _service.GetByAccountAsync(c.AccountId))!;

        // 15 days at 7.90 and 15 at 7.40 over 50,306.13, rounded once.
        Assert.Equal(320.70m, after.Projection[0].Gross);
        Assert.Equal(340.14m, after.EarnedGross);
    }

    [Fact]
    public async Task AFutureWithholding_OnlyAffectsPaymentsFromItsDate()
    {
        _reference.Rates.Add(new InterestWithholdingRate { Rate = 0.15m, EffectiveFrom = new DateOnly(2027, 1, 1) });

        var c = await OpenAsync();

        Assert.Equal(0.10m, c.Projection[0].WithholdingRate);
        Assert.Equal(0.15m, c.Projection[1].WithholdingRate);
    }

    [Fact]
    public async Task AtMaturity_ItWaits_AndRenewingStartsANewTermWithTheBalance()
    {
        var c = await AtAsync(await OpenAsync(), new DateOnly(2027, 11, 22));
        Assert.Equal(CertificateStatus.Matured, c.Status);

        await _service.RenewAsync(c.Id, 12, 8m);
        var renewed = (await _service.GetByAccountAsync(c.AccountId))!;

        Assert.Equal(CertificateStatus.Active, renewed.Status);
        Assert.Equal(53_746.94m, renewed.InitialAmount);
        Assert.Equal(new DateOnly(2027, 11, 22), renewed.OpeningDate);
        Assert.Equal(CertificateStatus.Renewed, Assert.Single(renewed.PreviousTerms).Status);
    }

    [Fact]
    public async Task AutomaticRenewal_AsksToConfirmTheRate()
    {
        var input = Example();
        input.AutoRenew = true;

        var c = await AtAsync(await OpenAsync(input), new DateOnly(2027, 11, 23));

        Assert.Equal(CertificateStatus.Active, c.Status);
        Assert.True(c.RateNeedsConfirmation);
        Assert.Contains(await _service.GetNoticesAsync(), n => n.Kind == CertificateNoticeKind.ConfirmRate);
    }

    [Fact]
    public async Task Liquidating_SendsEverythingAndClosesTheAccount()
    {
        var bank = await BankAsync();
        var c = await AtAsync(await OpenAsync(), new DateOnly(2027, 11, 22));

        await _service.LiquidateAsync(c.Id, bank.Id, _dates.Today);

        Assert.Equal(153_746.94m, await _balances.GetBalanceAsync(bank.Id));
        Assert.False(_accounts.Items.Single(a => a.Id == c.AccountId).IsActive);
        Assert.Equal(CertificateStatus.Liquidated, (await _service.GetByAccountAsync(c.AccountId))!.Status);
    }

    [Fact]
    public async Task CancellingEarly_RecordsThePenaltyAsAFinancialCost()
    {
        var bank = await BankAsync();
        var c = await OpenAsync();

        await _service.CancelEarlyAsync(c.Id, _dates.Today, 0m, 500m, bank.Id);

        Assert.Equal(500m, Assert.Single(_expenses.Items).Amount);
        Assert.Equal(CreditCardService.FinancialCostsName, _categories.Items.Single().Name);
        Assert.Equal(149_500m, await _balances.GetBalanceAsync(bank.Id));
        Assert.Equal(CertificateStatus.CancelledEarly, (await _service.GetByAccountAsync(c.AccountId))!.Status);
    }

    [Fact]
    public async Task AnExistingOne_StartingFromToday_UsesTheDeclaredBalance()
    {
        _dates.Today = new DateOnly(2027, 3, 1);
        var input = Example();
        input.GenerateHistory = false;
        input.CurrentBalance = 50_940m;
        input.InterestEarned = 1_040m;

        var c = await OpenAsync(input);

        Assert.Empty(c.Payments);
        Assert.Equal(50_940m, c.Balance);
        Assert.Equal(1_040m, c.EarnedGross);
        Assert.Equal(new DateOnly(2027, 3, 22), c.NextPaymentDate);
    }
}
