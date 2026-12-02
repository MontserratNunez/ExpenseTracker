using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.Debts;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 20: debts are loans and mortgages; every payment leaves from an account and is split into interest, charges and principal.</summary>
public class DebtPaymentFlowTests
{
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeDebtRepository _debts = new();
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly DebtService _service;
    private readonly AccountService _accountService;

    public DebtPaymentFlowTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        _service = new DebtService(_debts, _accounts, currency, _dates);
        _accountService = new AccountService(_accounts, new FakeRepository<Transfer>(), new FakeRepository<AccountAdjustment>(),
            new FakeRepository<Income>(), new FakeRepository<Expense>(), new FakeRepository<CreditCardPayment>(),
            new FakeRepository<CreditCardBalance>(), new FakeRepository<CreditCard>(), _debts, currency, _dates);
    }

    // The loan of the plan: 500,000 left at 5 %, so a month of interest is 2,083.33.
    private Task<DebtDto> AddLoanAsync(DebtType type = DebtType.Loan)
        => _service.CreateAsync(new DebtInput
        {
            Name = "Préstamo", DebtType = type, OriginalAmount = 1_000_000m, AnnualInterestRate = 5m, InitialPaidAmount = 500_000m,
            MonthlyPayment = 30_000m, PaymentDay = 5, StartDate = new DateOnly(2023, 1, 5)
        });

    private Task<DebtPaymentDto> PayAsync(int debtId, decimal amount, DebtPaymentKind kind = DebtPaymentKind.Installment,
        decimal? interest = null, decimal other = 0m, DateOnly? date = null, int? account = FakeAccounts.CashId)
        => _service.RegisterPaymentAsync(debtId, new DebtPaymentInput
        {
            Kind = kind, FromAccountId = account, Amount = amount, Date = date ?? new DateOnly(2026, 11, 5),
            InterestPortion = interest, OtherCharges = other
        });

    [Fact]
    public void Debts_AreOnlyLoansAndMortgages()
        => Assert.Equal(new[] { DebtType.Loan, DebtType.Mortgage }, Enum.GetValues<DebtType>());

    [Fact]
    public async Task AnInstallment_LowersTheBalanceOfTheAccountItCameFrom_AndShowsInItsStatement()
    {
        var debt = await AddLoanAsync();

        await PayAsync(debt.Id, 30_000m);

        var cash = await _accountService.GetByIdAsync(FakeAccounts.CashId);
        Assert.Equal(-30_000m, cash!.Balance);
        var line = Assert.Single((await _accountService.GetStatementAsync(FakeAccounts.CashId)).Lines, l => l.Kind == StatementKind.DebtPayment);
        Assert.Equal(-30_000m, line.Amount);
        Assert.Contains("Préstamo", line.Description);
        Assert.Single((await _accountService.GetStatementAsync(FakeAccounts.CashId, StatementFilter.DebtPayments)).Lines);
        Assert.True(cash.HasMovements);
    }

    [Fact]
    public async Task ThePaymentNeedsAnAccount_ThatIsActive_InTheCurrencyOfTheDebt_AndAlreadyOpen()
    {
        var debt = await AddLoanAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 30_000m, account: null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 30_000m, account: 99));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 30_000m, date: new DateOnly(1999, 12, 31)));
        await Assert.ThrowsAsync<ArgumentException>(() => PayAsync(debt.Id, 30_000m, date: new DateOnly(2026, 11, 19)));

        await _accounts.AddAsync(new Account { Name = "Dólares", AccountType = AccountType.Bank, Currency = Currency.USD, OpeningDate = new DateOnly(2026, 1, 1) });
        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 30_000m, account: 2));

        _accounts.Items.First().IsActive = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 30_000m));
        Assert.Empty((await _service.GetDetailAsync(debt.Id)).Payments);
    }

    [Fact]
    public async Task AnInstallment_IsSplitByTheRule_AndTheThreePartsAddUpToTheAmount()
    {
        var debt = await AddLoanAsync();

        var payment = await PayAsync(debt.Id, 30_000m);

        Assert.Equal(2_083.33m, payment.InterestPortion);
        Assert.Equal(27_916.67m, payment.PrincipalPortion);
        Assert.Equal(0m, payment.OtherCharges);
        Assert.Equal(payment.Amount, payment.InterestPortion + payment.PrincipalPortion + payment.OtherCharges);
    }

    [Fact]
    public async Task TheInsuranceIncludedInTheInstallment_IsNotPrincipal()
    {
        var debt = await AddLoanAsync(DebtType.Mortgage);

        var payment = await PayAsync(debt.Id, 30_000m, other: 1_200m);

        Assert.Equal(1_200m, payment.OtherCharges);
        Assert.Equal(2_083.33m, payment.InterestPortion);
        Assert.Equal(26_716.67m, payment.PrincipalPortion);
        var after = (await _service.GetDetailAsync(debt.Id)).Debt;
        Assert.Equal(500_000m - 26_716.67m, after.RemainingBalance);
        Assert.Equal(1_200m, after.OtherChargesPaid);
        await Assert.ThrowsAsync<ArgumentException>(() => PayAsync(debt.Id, 1_000m, other: 1_001m));
    }

    [Fact]
    public async Task WhatTheBankSaysAboutTheSplit_CanBeGivenWhenPaying_OrCorrectedAfterwards_AndTheBalanceFollows()
    {
        var debt = await AddLoanAsync();
        var payment = await PayAsync(debt.Id, 30_000m, interest: 3_000m);
        Assert.Equal(27_000m, payment.PrincipalPortion);
        Assert.Equal(473_000m, (await _service.GetDetailAsync(debt.Id)).Debt.RemainingBalance);

        var corrected = await _service.UpdatePaymentSplitAsync(debt.Id, payment.Id, new DebtPaymentSplitInput { InterestPortion = 2_500m, OtherCharges = 500m });

        Assert.Equal(27_000m, corrected.PrincipalPortion);
        Assert.Equal(500m, corrected.OtherCharges);
        Assert.Equal(473_000m, (await _service.GetDetailAsync(debt.Id)).Debt.RemainingBalance);

        await _service.UpdatePaymentSplitAsync(debt.Id, payment.Id, new DebtPaymentSplitInput { InterestPortion = 4_000m });
        Assert.Equal(474_000m, (await _service.GetDetailAsync(debt.Id)).Debt.RemainingBalance);   // less principal: more owed

        await Assert.ThrowsAsync<ArgumentException>(() => _service.UpdatePaymentSplitAsync(debt.Id, payment.Id, new DebtPaymentSplitInput { InterestPortion = 30_001m }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.UpdatePaymentSplitAsync(debt.Id, payment.Id, new DebtPaymentSplitInput { InterestPortion = -1m }));
    }

    [Fact]
    public async Task AnExtraPayment_GoesEntirelyToThePrincipal_AndShortensTheAmortization()
    {
        var debt = await AddLoanAsync();
        var before = await _service.GetAmortizationAsync(debt.Id);

        var preview = await _service.PreviewExtraPrincipalAsync(debt.Id, 100_000m);
        var payment = await PayAsync(debt.Id, 100_000m, DebtPaymentKind.ExtraPrincipal, date: new DateOnly(2026, 11, 10));
        var after = await _service.GetAmortizationAsync(debt.Id);

        Assert.Equal(0m, payment.InterestPortion);
        Assert.Equal(100_000m, payment.PrincipalPortion);
        Assert.Equal(400_000m, (await _service.GetDetailAsync(debt.Id)).Debt.RemainingBalance);
        Assert.True(preview.MonthsSaved > 0);
        Assert.True(preview.InterestSaved > 0);
        Assert.Equal(before.Rows.Count - preview.MonthsSaved, after.Rows.Count);
        Assert.True(after.Rows.Count < before.Rows.Count);
        Assert.Equal(new DateOnly(2026, 11, 5), after.Rows[0].Date);   // an extra payment is not this month's installment
    }

    [Fact]
    public async Task AnExtraPayment_CannotBeMoreThanTheBalance_OrBeSplit()
    {
        var debt = await AddLoanAsync();
        var extra = await PayAsync(debt.Id, 10_000m, DebtPaymentKind.ExtraPrincipal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(debt.Id, 500_001m, DebtPaymentKind.ExtraPrincipal));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.PreviewExtraPrincipalAsync(debt.Id, 500_001m));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdatePaymentSplitAsync(debt.Id, extra.Id, new DebtPaymentSplitInput { InterestPortion = 1m }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.PreviewExtraPrincipalAsync(debt.Id, 0m));
    }

    [Fact]
    public async Task PayingTheWholeBalance_SettlesTheDebt_AndDeletingThePaymentBringsItBack()
    {
        var debt = await AddLoanAsync();
        var payment = await PayAsync(debt.Id, 500_000m, DebtPaymentKind.ExtraPrincipal);
        Assert.True((await _service.GetDetailAsync(debt.Id)).Debt.IsClosed);
        Assert.Equal(-500_000m, (await _accountService.GetByIdAsync(FakeAccounts.CashId))!.Balance);

        await _service.DeletePaymentAsync(debt.Id, payment.Id);

        Assert.False((await _service.GetDetailAsync(debt.Id)).Debt.IsClosed);
        Assert.Equal(0m, (await _accountService.GetByIdAsync(FakeAccounts.CashId))!.Balance);
    }

    [Fact]
    public async Task TheCostOfTheDebt_ShowsTheInterestPaidAndTheInterestThatIsLeft()
    {
        var debt = await AddLoanAsync();
        await PayAsync(debt.Id, 30_000m);

        var cost = (await _service.GetDetailAsync(debt.Id)).Debt;

        Assert.Equal(2_083.33m, cost.InterestPaid);
        Assert.True(cost.InterestRemaining > 0);
        var schedule = await _service.GetAmortizationAsync(debt.Id);
        Assert.Equal(schedule.Rows.Sum(r => r.Interest), cost.InterestRemaining);
    }

    [Fact]
    public async Task APaymentFromBeforeAccountsExisted_HasNoAccount_AndMovesNone()
    {
        var debt = await AddLoanAsync();
        _debts.Items.Single().Payments.Add(new DebtPayment
        {
            Id = 50, DebtId = debt.Id, Amount = 1_000m, Date = new DateOnly(2026, 10, 5), InterestPortion = 100m, PrincipalPortion = 900m
        });

        var detail = await _service.GetDetailAsync(debt.Id);

        Assert.Null(Assert.Single(detail.Payments).FromAccountId);
        Assert.Equal(DebtPaymentKind.Installment, detail.Payments[0].Kind);
        Assert.Equal(0m, (await _accountService.GetByIdAsync(FakeAccounts.CashId))!.Balance);
    }
}
