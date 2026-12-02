using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Settings;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 19: cards owe per currency, close their cycle on a day, and are paid with a transfer that is not an expense.</summary>
public class CreditCardServiceTests
{
    private const int Food = 1;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<CreditCard> _cards = new();
    private readonly FakeRepository<CreditCardBalance> _balances = new();
    private readonly FakeRepository<CreditCardPayment> _payments = new();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly FakeRepository<AccountAdjustment> _adjustments = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly CurrencyService _currency;
    private readonly CreditCardService _service;
    private readonly ExpenseService _expenseService;
    private readonly AccountService _accountService;
    private readonly CategoryService _categoryService;

    public CreditCardServiceTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _ = _categories.AddAsync(new Category { Name = "Comida", Color = "#E67E22" });

        var skipped = new FakeRepository<SkippedOccurrence>();
        _expenses = new FakeExpenseRepository(_categories);
        var recurring = new FakeRecurringExpenseRepository(_categories, skipped);
        _currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        var ledger = new MonthlyLedgerService(_expenses, recurring, new FakeDebtRepository(), _currency, _dates);

        _service = new CreditCardService(_cards, _balances, _payments, _expenses, _accounts, _categories, _currency, _dates);
        _expenseService = new ExpenseService(_expenses, _categories, _accounts, _cards, _balances, recurring, _currency, ledger, _dates);
        _accountService = new AccountService(_accounts, _transfers, _adjustments, _incomes, _expenses, _payments, _balances, _cards, new FakeDebtRepository(), _currency, _dates);
        _categoryService = new CategoryService(_categories, _expenses, new FakeRepository<RecurringExpense>(), new FakeRepository<BudgetAllocation>(), new FakeRepository<Goal>());
    }

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static CreditCardBalanceInput Balance(Currency currency = Currency.DOP, decimal limit = 50_000m, decimal opening = 0m,
        decimal allowance = 0m, decimal? minimumPercent = null)
        => new()
        {
            Currency = currency, CreditLimit = limit, OpeningBalance = opening, OverLimitAllowance = allowance,
            OpeningDate = D(1, 1), MinimumPaymentPercent = minimumPercent
        };

    // The example of the plan: the cut is the 15th and the payment is due the 5th.
    private Task<CreditCardDto> AddCardAsync(string name = "Visa Banco X", params CreditCardBalanceInput[] balances)
        => _service.CreateAsync(new CreditCardInput
        {
            Name = name, Issuer = "Banco X", StatementDay = 15, DueDay = 5,
            Balances = balances.Length == 0 ? new List<CreditCardBalanceInput> { Balance() } : balances.ToList()
        });

    private Task<ExpenseDto> BuyAsync(int balanceId, decimal amount, DateOnly date, Currency currency = Currency.DOP, decimal? charged = null)
        => _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Compra", Amount = amount, Currency = currency, CategoryId = Food, Date = date,
            PaymentMethod = PaymentMethod.CreditCard, CreditCardBalanceId = balanceId, ChargedAmount = charged
        });

    private Task<int> PayAsync(int balanceId, decimal debited, DateOnly date, decimal credited = 0m, int account = FakeAccounts.CashId)
        => _service.PayAsync(new CreditCardPaymentInput
        {
            CreditCardBalanceId = balanceId, FromAccountId = account, AmountDebited = debited, AmountCredited = credited, Date = date
        });

    // ---------- The billing cycle ----------

    [Fact]
    public void Cycle_APurchaseAfterTheCutGoesInTheNextStatement_AndItsPaymentIsDueTheMonthAfter()
    {
        var statement = CreditCardCycle.StatementOnOrAfter(D(11, 16), 15);

        Assert.Equal(D(12, 15), statement);
        Assert.Equal(D(1, 5, 2027), CreditCardCycle.DueDate(statement, 15, 5));
        Assert.Equal(D(11, 15), CreditCardCycle.StatementOnOrAfter(D(11, 15), 15));   // the day of the cut still goes in that cut
    }

    [Fact]
    public void Cycle_TheDueDateIsInTheSameMonthWhenItComesAfterTheCut()
    {
        Assert.Equal(D(11, 25), CreditCardCycle.DueDate(D(11, 5), statementDay: 5, dueDay: 25));
        Assert.Equal(D(11, 15), CreditCardCycle.LastStatementOnOrBefore(D(11, 18), 15));
        Assert.Equal(D(10, 15), CreditCardCycle.LastStatementOnOrBefore(D(11, 14), 15));
    }

    [Fact]
    public void Cycle_ADayThatDoesNotExistBecomesTheLastDayOfTheMonth()
        => Assert.Equal(D(2, 28, 2027), CreditCardCycle.InMonth(2027, 2, 31));

    // ---------- Balances per currency ----------

    [Fact]
    public async Task ACardWithTwoCurrencies_KeepsLimitsDebtAndAvailableApart()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        var card = await AddCardAsync("Visa", Balance(Currency.DOP, 50_000m), Balance(Currency.USD, 1_000m, opening: 100m));
        var dop = card.Balances.Single(b => b.Currency == Currency.DOP);
        var usd = card.Balances.Single(b => b.Currency == Currency.USD);
        await BuyAsync(dop.Id, 4_000m, D(11, 10));

        var loaded = await _service.GetByIdAsync(card.Id);

        var dopNow = loaded!.Balances.Single(b => b.Currency == Currency.DOP);
        var usdNow = loaded.Balances.Single(b => b.Currency == Currency.USD);
        Assert.Equal(4_000m, dopNow.Debt);
        Assert.Equal(46_000m, dopNow.Available);
        Assert.Equal(100m, usdNow.Debt);
        Assert.Equal(900m, usdNow.Available);
        Assert.Equal(4_000m + 100m * 60m, (await _service.GetSummaryAsync()).TotalDebtInBase);
        Assert.Equal(usd.Id, usdNow.Id);
    }

    [Fact]
    public async Task TheAvailableIncludesTheOverLimitAllowance()
    {
        var card = await AddCardAsync(balances: Balance(limit: 10_000m, allowance: 1_000m, opening: 2_000m));

        var balance = card.Balances.Single();

        Assert.Equal(9_000m, balance.Available);
        Assert.Equal(0.2m, balance.Utilization);
    }

    // ---------- Purchases and payments ----------

    [Fact]
    public async Task APurchaseThenItsPayment_CountsTheMonthSpendingOnlyOnce()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();

        await BuyAsync(balance.Id, 4_000m, D(11, 10));
        await _accountService.CreateAsync(new AccountInput { Name = "Banco X", AccountType = AccountType.Bank, Currency = Currency.DOP, OpeningBalance = 10_000m, OpeningDate = D(1, 1) });
        var bank = (await _accountService.ListAsync()).Single(a => a.Name == "Banco X");
        await PayAsync(balance.Id, 4_000m, D(11, 12), account: bank.Id);

        var month = await _expenseService.GetMonthAsync(2026, 11);

        Assert.Equal(4_000m, month.TotalSpent);                                   // the purchase, once
        Assert.Equal(0m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
        Assert.Equal(6_000m, (await _accountService.GetByIdAsync(bank.Id))!.Balance);   // the account paid it
    }

    [Fact]
    public async Task APayment_AppearsInTheStatementOfItsAccount_NotAsAnExpense()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 1_500m, D(11, 10));
        await PayAsync(balance.Id, 1_500m, D(11, 12));

        var statement = await _accountService.GetStatementAsync(FakeAccounts.CashId);

        var line = Assert.Single(statement.Lines, l => l.Kind == StatementKind.CardPayment);
        Assert.Equal(-1_500m, line.Amount);
        Assert.Contains("Visa Banco X", line.Description);
        Assert.DoesNotContain(statement.Lines, l => l.Kind == StatementKind.Expense);
        Assert.Single((await _accountService.GetStatementAsync(FakeAccounts.CashId, StatementFilter.CardPayments)).Lines);
    }

    [Fact]
    public async Task APaymentInPesos_ToADollarBalance_KeepsTheRateTheBankApplied()
    {
        var card = await AddCardAsync(balances: Balance(Currency.USD, 2_000m, opening: 300m));
        var balance = card.Balances.Single();

        await PayAsync(balance.Id, 6_150m, D(11, 12), credited: 100m);

        var cycle = await _service.GetCycleAsync(balance.Id, D(11, 15));
        var payment = Assert.Single(cycle.Movements, m => m.Kind == CardMovementKind.Payment);
        Assert.Equal(-100m, payment.Amount);
        Assert.Equal(6_150m, payment.AmountDebited);
        Assert.Equal(Currency.DOP, payment.AccountCurrency);
        Assert.Equal(61.5m, payment.RateApplied);
        Assert.Equal(200m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
    }

    [Fact]
    public async Task APayment_CannotBeBiggerThanTheDebt_NorFutureNorFromAClosedAccount()
    {
        var card = await AddCardAsync(balances: Balance(opening: 1_000m));
        var balance = card.Balances.Single();

        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(balance.Id, 1_001m, D(11, 12)));
        await Assert.ThrowsAsync<ArgumentException>(() => PayAsync(balance.Id, 100m, D(11, 19)));
        await Assert.ThrowsAsync<ArgumentException>(() => PayAsync(balance.Id, 0m, D(11, 12)));

        _accounts.Items.Single().IsActive = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => PayAsync(balance.Id, 100m, D(11, 12)));
    }

    [Fact]
    public async Task ARefund_LowersTheDebt_AndDeletingAPaymentRaisesItAgain()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 3_000m, D(11, 10));
        await _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Devolución", Amount = 500m, CategoryId = Food, Date = D(11, 11), IsRefund = true,
            PaymentMethod = PaymentMethod.CreditCard, CreditCardBalanceId = balance.Id
        });
        var payment = await PayAsync(balance.Id, 1_000m, D(11, 12));
        Assert.Equal(1_500m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);

        await _service.DeletePaymentAsync(payment);

        Assert.Equal(2_500m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
    }

    // ---------- Purchases with another currency ----------

    [Fact]
    public async Task ADollarPurchaseOnAPesoOnlyCard_IsChargedWithTheAmountTheUserGaveOrAnEstimate()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        var card = await AddCardAsync();
        var balance = card.Balances.Single();

        var estimated = await BuyAsync(balance.Id, 100m, D(11, 10), Currency.USD);
        var given = await BuyAsync(balance.Id, 100m, D(11, 11), Currency.USD, charged: 6_150m);

        Assert.Equal(6_000m, estimated.ChargedAmount);
        Assert.Equal(6_150m, given.ChargedAmount);
        Assert.Equal(12_150m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
    }

    [Fact]
    public async Task ADollarPurchaseOnADollarBalance_IsNotConverted()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        var card = await AddCardAsync(balances: Balance(Currency.USD, 1_000m));

        var purchase = await BuyAsync(card.Balances.Single().Id, 100m, D(11, 10), Currency.USD);

        Assert.Null(purchase.ChargedAmount);
        Assert.Equal(6_000m, purchase.AmountInBase);   // reports convert it to the base currency
        Assert.Equal(100m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
    }

    [Fact]
    public async Task ACardPurchase_NeedsAnActiveCardThatAlreadyExisted()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuyAsync(balance.Id, 100m, D(12, 31, 2025)));   // before it was registered
        await Assert.ThrowsAsync<InvalidOperationException>(() => BuyAsync(999, 100m, D(11, 10)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Compra", Amount = 10m, CategoryId = Food, Date = D(11, 10), PaymentMethod = PaymentMethod.CreditCard
        }));

        await _service.UpdateAsync(card.Id, new CreditCardInput { Name = card.Name, StatementDay = 15, DueDay = 5, IsActive = false, Balances = { Balance() } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => BuyAsync(balance.Id, 100m, D(11, 10)));
    }

    // ---------- Statement of the cycle ----------

    [Fact]
    public async Task APurchaseOfTheNovember16th_EntersTheCycleDueInJanuary()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 700m, D(11, 14));    // closes the 15th of November
        await BuyAsync(balance.Id, 900m, D(11, 16));    // the next cycle

        var now = (await _service.GetByIdAsync(card.Id))!.Balances.Single();
        var current = await _service.GetCycleAsync(balance.Id);
        var closed = await _service.GetCycleAsync(balance.Id, D(11, 15));

        Assert.Equal(D(11, 15), now.LastStatementDate);
        Assert.Equal(700m, now.StatementBalance);
        Assert.Equal(700m, now.ToPay);
        Assert.Equal(D(12, 5), now.DueDate);
        Assert.Equal(900m, now.CycleSpending);
        Assert.True(current.IsCurrent);
        Assert.Equal(D(12, 15), current.StatementDate);
        Assert.Equal(D(1, 5, 2027), current.DueDate);
        Assert.Equal(900m, current.Charged);
        Assert.False(closed.IsCurrent);
        Assert.Equal(700m, closed.Charged);
        Assert.True(closed.HasPrevious || closed.StatementDate == D(11, 15));
    }

    [Fact]
    public async Task WhatWasPaidSinceTheCut_ReducesWhatIsLeftToPay_AndTheMinimumFollowsThePercent()
    {
        var card = await AddCardAsync(balances: Balance(minimumPercent: 10m));
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 18_400m, D(11, 10));
        await PayAsync(balance.Id, 5_000m, D(11, 16));

        var now = (await _service.GetByIdAsync(card.Id))!.Balances.Single();

        Assert.Equal(18_400m, now.StatementBalance);
        Assert.Equal(5_000m, now.PaidSinceStatement);
        Assert.Equal(13_400m, now.ToPay);
        Assert.Equal(1_840m, now.MinimumPayment);
    }

    // ---------- Alerts ----------

    [Fact]
    public async Task TheAlertOfAnUpcomingPayment_AppearsFiveDaysBeforeTheDueDate_AndTheOverdueOneAfter()
    {
        var card = await AddCardAsync();
        await BuyAsync(card.Balances.Single().Id, 1_000m, D(11, 10));

        _dates.Today = D(11, 29);   // six days before the 5th
        Assert.DoesNotContain(CardAlert.PaymentSoon, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts);

        _dates.Today = D(11, 30);   // five days
        Assert.Contains(CardAlert.PaymentSoon, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts);

        _dates.Today = D(12, 5);    // the due day itself is not late yet
        var onTime = (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts;
        Assert.Contains(CardAlert.PaymentSoon, onTime);
        Assert.DoesNotContain(CardAlert.PaymentOverdue, onTime);

        _dates.Today = D(12, 6);
        var late = (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts;
        Assert.Contains(CardAlert.PaymentOverdue, late);
        Assert.DoesNotContain(CardAlert.PaymentSoon, late);
    }

    [Fact]
    public async Task APaidStatement_RaisesNoPaymentAlert()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 1_000m, D(11, 10));
        await PayAsync(balance.Id, 1_000m, D(11, 16));
        _dates.Today = D(12, 6);

        var alerts = (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts;

        Assert.DoesNotContain(CardAlert.PaymentOverdue, alerts);
        Assert.DoesNotContain(CardAlert.PaymentSoon, alerts);
    }

    [Fact]
    public async Task TheUtilizationAndLimitAlerts_AppearAtTheirThresholds()
    {
        var card = await AddCardAsync(balances: Balance(limit: 10_000m, allowance: 1_000m));
        var id = card.Balances.Single().Id;

        await BuyAsync(id, 6_900m, D(11, 10));
        Assert.Empty((await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts.Where(a => a is CardAlert.HighUtilization or CardAlert.OverLimit));

        await BuyAsync(id, 100m, D(11, 11));   // 70 %
        Assert.Contains(CardAlert.HighUtilization, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts);

        await BuyAsync(id, 3_500m, D(11, 12)); // 10,500: over the limit, inside the allowance
        var over = (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts;
        Assert.Contains(CardAlert.OverLimit, over);
        Assert.DoesNotContain(CardAlert.OverAllowance, over);

        await BuyAsync(id, 1_000m, D(11, 13)); // 11,500: over the allowance too
        Assert.Contains(CardAlert.OverAllowance, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Alerts);
    }

    // ---------- What the bank charges ----------

    [Fact]
    public async Task ABankCharge_IsARealExpenseInTheSystemCategory_AndRaisesTheDebt()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();

        await _service.ChargeAsync(new CardChargeInput { CreditCardBalanceId = balance.Id, Name = "Intereses", Amount = 850m, Date = D(11, 15) });

        var category = Assert.Single(_categories.Items, c => c.IsSystem);
        Assert.Equal(CreditCardService.FinancialCostsName, category.Name);
        Assert.Equal("percent", category.Icon);
        var expense = Assert.Single(_expenses.Items);
        Assert.Equal(category.Id, expense.CategoryId);
        Assert.Equal(PaymentMethod.CreditCard, expense.PaymentMethod);
        Assert.Equal(850m, (await _service.GetByIdAsync(card.Id))!.Balances.Single().Debt);
        var movement = Assert.Single((await _service.GetCycleAsync(balance.Id, D(11, 15))).Movements, m => m.Kind == CardMovementKind.Charge);
        Assert.Equal(850m, movement.Amount);

        await _service.ChargeAsync(new CardChargeInput { CreditCardBalanceId = balance.Id, Name = "Seguro", Amount = 100m, Date = D(11, 16) });
        Assert.Single(_categories.Items, c => c.IsSystem);   // it is made once
    }

    [Fact]
    public async Task TheSystemCategory_CannotBeRenamedDeactivatedOrDeleted()
    {
        var card = await AddCardAsync();
        await _service.ChargeAsync(new CardChargeInput { CreditCardBalanceId = card.Balances.Single().Id, Name = "Intereses", Amount = 10m, Date = D(11, 15) });
        var id = _categories.Items.Single(c => c.IsSystem).Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _categoryService.UpdateAsync(id, new CategoryInput { Name = "Otro nombre", Color = "#000000" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _categoryService.SetActiveAsync(id, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _categoryService.DeleteAsync(id));
        Assert.True((await _categoryService.ListAsync()).Single(c => c.Id == id).IsSystem);
    }

    [Fact]
    public async Task AUserCategoryWithTheSameName_BecomesTheSystemOne()
    {
        _categories.Items.Add(new Category { Id = 7, Name = CreditCardService.FinancialCostsName, Color = "#123456", IsActive = false });
        var card = await AddCardAsync();

        await _service.ChargeAsync(new CardChargeInput { CreditCardBalanceId = card.Balances.Single().Id, Name = "Intereses", Amount = 10m, Date = D(11, 15) });

        var category = _categories.Items.Single(c => c.Id == 7);
        Assert.True(category.IsSystem);
        Assert.True(category.IsActive);
    }

    // ---------- The cards themselves ----------

    [Fact]
    public async Task ACard_ValidatesItsDaysLimitsAndCurrencies()
    {
        CreditCardInput Input(Action<CreditCardInput> change)
        {
            var input = new CreditCardInput { Name = "Visa", StatementDay = 15, DueDay = 5, Balances = { Balance() } };
            change(input);
            return input;
        }

        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.Name = " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.StatementDay = 29)));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.DueDay = 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.Balances.Clear())));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.Balances.Add(Balance()))));   // DOP twice
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.Balances[0].CreditLimit = 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(Input(i => i.Balances[0].OpeningDate = D(11, 19))));

        await _service.CreateAsync(Input(_ => { }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(Input(i => i.Name = "visa")));
    }

    [Fact]
    public async Task EditingACard_ChangesItsLimits_AddsACurrency_AndKeepsTheCurrencyWithMovements()
    {
        var card = await AddCardAsync();
        var dop = card.Balances.Single();
        await BuyAsync(dop.Id, 1_000m, D(11, 10));

        var input = new CreditCardInput
        {
            Name = "Visa Banco X", StatementDay = 20, DueDay = 10,
            Balances = { Balance(Currency.DOP, 80_000m), Balance(Currency.USD, 500m) }
        };
        var edited = await _service.UpdateAsync(card.Id, input);

        Assert.Equal(2, edited.Balances.Count);
        Assert.Equal(80_000m, edited.Balances.Single(b => b.Currency == Currency.DOP).CreditLimit);
        Assert.Equal(dop.Id, edited.Balances.Single(b => b.Currency == Currency.DOP).Id);
        Assert.Equal(20, edited.StatementDay);

        input.Balances.RemoveAll(b => b.Currency == Currency.DOP);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateAsync(card.Id, input));   // DOP has a purchase
    }

    [Fact]
    public async Task ACardWithDebt_CannotBeDeactivated_AndOneWithMovementsCannotBeDeleted()
    {
        var card = await AddCardAsync();
        var balance = card.Balances.Single();
        await BuyAsync(balance.Id, 1_000m, D(11, 10));

        CreditCardInput Inactive() => new() { Name = card.Name, StatementDay = 15, DueDay = 5, IsActive = false, Balances = { Balance() } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateAsync(card.Id, Inactive()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteAsync(card.Id));

        await PayAsync(balance.Id, 1_000m, D(11, 12));
        Assert.False((await _service.UpdateAsync(card.Id, Inactive())).IsActive);

        var empty = await AddCardAsync("Sin uso");
        await _service.DeleteAsync(empty.Id);
        Assert.DoesNotContain(await _service.ListAsync(), c => c.Id == empty.Id);
    }

    [Fact]
    public void ACard_HasNoFieldForTheNumberTheSecurityCodeOrTheExpiry()
    {
        var names = new[] { typeof(CreditCard), typeof(CreditCardBalance), typeof(CreditCardPayment), typeof(CreditCardInput), typeof(CreditCardBalanceInput) }
            .SelectMany(t => t.GetProperties().Select(p => p.Name.ToLower()))
            .ToList();

        Assert.DoesNotContain(names, n => n.Contains("number") || n.Contains("cvv") || n.Contains("expir") || n.Contains("pan") || n.Contains("security"));
    }
}
