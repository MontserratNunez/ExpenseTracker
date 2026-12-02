using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.Budget;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 18: what is expected is not real until it is confirmed, and every movement says which account it touched.</summary>
public class OccurrenceFlowTests
{
    private const int Food = 1;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeRepository<SkippedOccurrence> _skipped = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly FakeRepository<AccountAdjustment> _adjustments = new();
    private readonly FakeIncomeSourceRepository _sources = new();
    private readonly FakeBudgetPlanRepository _plans = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FakeRecurringExpenseRepository _recurring;
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly CurrencyService _currency;
    private readonly IncomeService _income;
    private readonly ExpenseService _expenseService;
    private readonly RecurringExpenseService _templates;
    private readonly AccountService _accountService;
    private readonly AutoConfirmService _auto;
    private readonly SavingsImpactService _impact;
    private readonly BudgetService _budget;

    public OccurrenceFlowTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _categories.Items.Add(new Category { Id = Food, Name = "Comida", Color = "#E67E22" });

        _expenses = new FakeExpenseRepository(_categories);
        _recurring = new FakeRecurringExpenseRepository(_categories, _skipped);
        _currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        _income = new IncomeService(_sources, _incomes, _plans, _accounts, _skipped, _currency, _dates);
        var ledger = new MonthlyLedgerService(_expenses, _recurring, new FakeDebtRepository(), _currency, _dates);
        _expenseService = new ExpenseService(_expenses, _categories, _accounts, new FakeRepository<CreditCard>(), new FakeRepository<CreditCardBalance>(), _recurring, _currency, ledger, _dates);
        _templates = new RecurringExpenseService(_recurring, _expenses, _skipped, _categories, _accounts, _currency, _dates);
        _accountService = new AccountService(_accounts, _transfers, _adjustments, _incomes, _expenses, new FakeRepository<CreditCardPayment>(), new FakeRepository<CreditCardBalance>(), new FakeRepository<CreditCard>(), new FakeDebtRepository(), _currency, _dates);
        _auto = new AutoConfirmService(_templates, _income, _dates);
        _budget = new BudgetService(_plans, _categories, _expenses, ledger, _income, _dates);
        _impact = new SavingsImpactService(_budget, _expenses, _recurring, _currency, _dates);
    }

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private Task AddTemplateAsync(string name, decimal amount, DateOnly start, bool auto = false, DateOnly? end = null)
        => _templates.CreateAsync(new RecurringExpenseInput
        {
            Name = name, Amount = amount, StartDate = start, EndDate = end, Frequency = Frequency.Monthly, CategoryId = Food,
            DefaultPaymentMethod = PaymentMethod.Cash, DefaultAccountId = FakeAccounts.CashId, AutoConfirm = auto
        });

    private async Task<int> AddSalaryAsync(decimal amount = 50_000m, bool auto = false, int? account = FakeAccounts.CashId)
        => (await _income.CreateSourceAsync(new IncomeSourceInput
        {
            Name = "Sueldo", Amount = amount, StartDate = D(1, 15), DefaultAccountId = account, AutoConfirm = auto
        })).Id;

    private Task<IncomeDto> ConfirmIncomeAsync(int sourceId, decimal amount, DateOnly occurrence, DateOnly? arrivedOn = null)
        => _income.CreateAsync(new IncomeInput
        {
            Description = "Sueldo", Amount = amount, AccountId = FakeAccounts.CashId, Date = arrivedOn ?? occurrence,
            IncomeSourceId = sourceId, OccurrenceDate = occurrence
        });

    // ---------- Recurring expenses that confirm themselves ----------

    [Fact]
    public async Task AutoConfirm_ConfirmsEveryDueOccurrenceOnce_InTheDefaultAccount()
    {
        await AddTemplateAsync("Netflix", 605m, D(9, 15), auto: true);

        var first = await _auto.RunAsync();
        var second = await _auto.RunAsync(force: true);

        Assert.Equal(3, first);   // Sep 15, Oct 15 and Nov 15 (today is Nov 18)
        Assert.Equal(0, second);  // never twice
        Assert.Equal(3, _expenses.Items.Count);
        Assert.All(_expenses.Items, e =>
        {
            Assert.Equal(FakeAccounts.CashId, e.AccountId);
            Assert.Equal(PaymentMethod.Cash, e.PaymentMethod);
            Assert.Equal(e.Date, e.OccurrenceDate);
        });
    }

    [Fact]
    public async Task AutoConfirm_RunsOncePerDay_UnlessForced()
    {
        await AddTemplateAsync("Netflix", 605m, D(11, 1), auto: true);
        Assert.Equal(1, await _auto.RunAsync());

        _dates.Today = D(11, 19);
        await AddTemplateAsync("Gym", 100m, D(11, 1), auto: true);

        Assert.Equal(1, await _auto.RunAsync());          // a new day: Gym is confirmed
        await AddTemplateAsync("Luz", 100m, D(11, 1), auto: true);
        Assert.Equal(0, await _auto.RunAsync());          // same day: nothing is looked at again
        Assert.Equal(1, await _auto.RunAsync(force: true));
    }

    [Fact]
    public async Task AutoConfirm_DoesNotFillThePastBeforeTheTemplateExisted()
    {
        await AddTemplateAsync("Netflix", 605m, D(1, 15), auto: true);
        _recurring.Items.Single().CreatedAtUtc = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        var confirmed = await _auto.RunAsync();

        Assert.Equal(1, confirmed);   // only Nov 15: January to October were never asked for
        Assert.Equal(D(11, 15), Assert.Single(_expenses.Items).Date);
    }

    [Fact]
    public async Task AutoConfirm_LeavesSkippedOccurrencesAlone_AndTemplatesThatAreNotAutomatic()
    {
        await AddTemplateAsync("Netflix", 605m, D(10, 15), auto: true);
        await AddTemplateAsync("Luz", 1_300m, D(10, 20), auto: false);
        await _templates.SkipAsync(1, D(10, 15));

        await _auto.RunAsync();

        var confirmed = Assert.Single(_expenses.Items);
        Assert.Equal(D(11, 15), confirmed.Date);
        Assert.Equal("Netflix", confirmed.Name);
    }

    [Fact]
    public async Task AutoConfirm_WaitsForTheUser_WhenTheAccountCannotBeUsed()
    {
        await AddTemplateAsync("Netflix", 605m, D(11, 1), auto: true);
        _accounts.Items.Single().IsActive = false;

        Assert.Equal(0, await _auto.RunAsync());
        Assert.Empty(_expenses.Items);
    }

    [Fact]
    public async Task AutoConfirm_NeedsAnOrigin()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _templates.CreateAsync(new RecurringExpenseInput
        {
            Name = "Netflix", Amount = 605m, StartDate = D(11, 1), CategoryId = Food, AutoConfirm = true, DefaultPaymentMethod = PaymentMethod.Cash
        }));
    }

    [Fact]
    public async Task Template_EndStopsFutureOccurrences_AndDeleteKeepsWhatWasConfirmed()
    {
        await AddTemplateAsync("Gym", 500m, D(1, 5));
        await _expenseService.CreateAsync(new ExpenseInput
        {
            AccountId = FakeAccounts.CashId, Name = "Gym", Amount = 500m, CategoryId = Food, Date = D(11, 5),
            RecurringExpenseId = 1, OccurrenceDate = D(11, 5)
        });

        await _templates.EndAsync(1);
        Assert.Equal(D(11, 18), _recurring.Items.Single().EndDate);
        Assert.Single(await _templates.ListAsync(), t => t.Name == "Gym" && t.EndDate == D(11, 18));

        await _templates.DeleteAsync(1);
        Assert.Empty(_recurring.Items);
        Assert.Single(_expenses.Items);   // the confirmed expense is real money: it stays
        await Assert.ThrowsAsync<InvalidOperationException>(() => _templates.DeleteAsync(1));
    }

    [Fact]
    public async Task Template_ListShowsTheNextOccurrenceThatIsNotConfirmedOrSkipped()
    {
        await AddTemplateAsync("Gym", 500m, D(1, 5));
        await _templates.SkipAsync(1, D(11, 5));
        await _templates.SkipAsync(1, D(12, 5));

        var gym = Assert.Single(await _templates.ListAsync());

        Assert.Equal(D(1, 5, 2027), gym.NextDate);
    }

    // ---------- Incomes that are expected ----------

    [Fact]
    public async Task ExpectedIncome_CountsForTheMonth_UntilItIsConfirmedWithWhatReallyArrived()
    {
        var salary = await AddSalaryAsync();

        var expected = await _income.GetExpectedAsync(2026, 11);
        Assert.Equal(OccurrenceState.ToConfirm, Assert.Single(expected).State);     // Nov 15, today is Nov 18
        Assert.Equal(50_000m, (await _income.GetMonthlyIncomeAsync(2026, 11)).Total);

        await ConfirmIncomeAsync(salary, 48_500m, D(11, 15));   // it arrived with deductions

        var month = await _income.GetMonthlyIncomeAsync(2026, 11);
        Assert.Empty(await _income.GetExpectedAsync(2026, 11));
        Assert.Equal(48_500m, month.Total);
        var line = Assert.Single(month.Lines);
        Assert.True(line.IsRecurring);
        Assert.Null(line.State);
        Assert.Equal(FakeAccounts.CashId, line.AccountId);
    }

    [Fact]
    public async Task ExpectedIncome_OfAFutureDate_IsScheduled()
    {
        await AddSalaryAsync();

        var december = await _income.GetExpectedAsync(2026, 12);

        Assert.Equal(OccurrenceState.Scheduled, Assert.Single(december).State);
    }

    [Fact]
    public async Task ASkippedIncome_StopsCounting_AndCanBeRestored()
    {
        var salary = await AddSalaryAsync();

        await _income.SkipAsync(salary, D(11, 15));
        Assert.Equal(0m, (await _income.GetMonthlyIncomeAsync(2026, 11)).Total);
        Assert.Empty(await _income.GetExpectedAsync(2026, 11));
        Assert.Equal(50_000m, (await _income.GetMonthlyIncomeAsync(2026, 12)).Total);

        await _income.UnskipAsync(salary, D(11, 15));
        Assert.Equal(50_000m, (await _income.GetMonthlyIncomeAsync(2026, 11)).Total);
    }

    [Fact]
    public async Task AnIncomeOccurrence_CannotBeConfirmedTwice_NorOnAWrongDate_NorSkippedOnceConfirmed()
    {
        var salary = await AddSalaryAsync();
        await ConfirmIncomeAsync(salary, 50_000m, D(11, 15));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmIncomeAsync(salary, 50_000m, D(11, 15)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmIncomeAsync(salary, 50_000m, D(11, 16)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _income.SkipAsync(salary, D(11, 15)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _income.SkipAsync(salary, D(11, 16)));
    }

    [Fact]
    public async Task DeletingAConfirmedIncome_MakesItExpectedAgain()
    {
        var salary = await AddSalaryAsync();
        var confirmed = await ConfirmIncomeAsync(salary, 50_000m, D(11, 15));

        await _income.DeleteAsync(confirmed.Id);

        Assert.Single(await _income.GetExpectedAsync(2026, 11));
    }

    [Fact]
    public async Task AutoConfirmedIncome_ArrivesInItsAccount_Once()
    {
        await AddSalaryAsync(auto: true);
        _sources.Items.Single().CreatedAtUtc = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        var first = await _auto.RunAsync();
        var second = await _auto.RunAsync(force: true);

        Assert.Equal(1, first);   // only the Nov 15 one: it was created in November
        Assert.Equal(0, second);
        var income = Assert.Single(_incomes.Items);
        Assert.Equal(FakeAccounts.CashId, income.AccountId);
        Assert.Equal(50_000m, income.Amount);
        Assert.Equal(D(11, 15), income.OccurrenceDate);
    }

    [Fact]
    public async Task ASourceThatAutoConfirms_NeedsAnAccount_AndOneWithConfirmedIncomeCannotBeDeleted()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => AddSalaryAsync(auto: true, account: null));

        var source = (await _income.CreateSourceAsync(new IncomeSourceInput
        {
            Name = "Nuevo", Amount = 1_000m, StartDate = D(11, 1), DefaultAccountId = FakeAccounts.CashId
        })).Id;
        await ConfirmIncomeAsync(source, 1_000m, D(11, 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _income.DeleteSourceAsync(source));
    }

    [Fact]
    public async Task ProjectedIncome_UsesWhatIsStillExpected_NotWhatWasAlreadyConfirmedOrSkipped()
    {
        var salary = await AddSalaryAsync();
        await ConfirmIncomeAsync(salary, 48_500m, D(11, 15));
        await _income.SkipAsync(salary, D(12, 15));

        var projected = await _income.GetProjectedIncomeByMonthAsync(D(11, 1), D(1, 31, 2027));

        Assert.Equal(48_500m, projected[D(11, 1)]);   // the confirmed one, counted once
        Assert.Equal(0m, projected[D(12, 1)]);        // skipped
        Assert.Equal(50_000m, projected[D(1, 1, 2027)]);
    }

    // ---------- The balance of an account ----------

    [Fact]
    public async Task TheBalance_TakesTheExpensesAndIncomes_ButNotWhatIsOnlyExpected()
    {
        await AddSalaryAsync();
        await AddTemplateAsync("Luz", 1_300m, D(1, 20));
        await ConfirmIncomeAsync(1, 50_000m, D(11, 15));
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Super", Amount = 2_000m, CategoryId = Food, Date = D(11, 5) });
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Super", Amount = 500m, CategoryId = Food, Date = D(11, 6), IsRefund = true });

        var cash = (await _accountService.ListAsync()).Single();

        Assert.Equal(50_000m - 2_000m + 500m, cash.Balance);   // the expected light of Nov 20 moves nothing
        Assert.True(cash.HasMovements);
    }

    [Fact]
    public async Task TheStatement_ListsIncomesExpensesAndRefunds_WithTheRunningBalance()
    {
        await AddSalaryAsync();
        await ConfirmIncomeAsync(1, 50_000m, D(11, 15));
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Super", Amount = 2_000m, CategoryId = Food, Date = D(11, 5) });
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Super", Amount = 500m, CategoryId = Food, Date = D(11, 6), IsRefund = true });
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Futuro", Amount = 700m, CategoryId = Food, Date = D(11, 30) });

        var statement = await _accountService.GetStatementAsync(FakeAccounts.CashId);

        // What is dated after today is not in the balance, so it is not in the statement either.
        Assert.Equal(new[] { StatementKind.Income, StatementKind.Refund, StatementKind.Expense, StatementKind.Opening }, statement.Lines.Select(l => l.Kind));
        Assert.Equal(statement.Account.Balance, statement.Lines[0].BalanceAfter);
        Assert.Equal(48_500m, statement.Account.Balance);
        Assert.Single((await _accountService.GetStatementAsync(FakeAccounts.CashId, StatementFilter.Incomes)).Lines);
        Assert.Equal(2, (await _accountService.GetStatementAsync(FakeAccounts.CashId, StatementFilter.Expenses)).Lines.Count);
    }

    [Fact]
    public async Task AnAccountWithAnExpense_CannotBeDeleted()
    {
        await _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = "Super", Amount = 10m, CategoryId = Food, Date = D(11, 5) });

        await Assert.ThrowsAsync<InvalidOperationException>(() => _accountService.DeleteAsync(FakeAccounts.CashId));
    }

    // ---------- The effect on the savings ----------

    [Fact]
    public async Task ConfirmingAnOccurrence_ReplacesItsExpectedAmount_InTheSavingsPreview()
    {
        // Income 30,000 and a reserve of 5,000: 25,000 can be spent. A monthly template of 24,000 is expected on the 20th.
        await _income.CreateSourceAsync(new IncomeSourceInput { Name = "Sueldo", Amount = 30_000m, StartDate = D(1, 1), DefaultAccountId = FakeAccounts.CashId });
        await _plans.AddAsync(new BudgetPlan { Name = "Plan", EffectiveFrom = D(1, 1), SavingsValue = 5_000m, AlertThresholdPercent = 15m });
        await AddTemplateAsync("Alquiler", 24_000m, D(1, 20));

        ExpenseInput Confirm(decimal amount) => new()
        {
            AccountId = FakeAccounts.CashId, Name = "Alquiler", Amount = amount, CategoryId = Food, Date = D(11, 18),
            RecurringExpenseId = 1, OccurrenceDate = D(11, 20)
        };

        var same = await _impact.PreviewAsync(Confirm(24_000m));
        var more = await _impact.PreviewAsync(Confirm(26_000m));

        Assert.Null(same.Warning);                                                     // it was already counted as pending
        Assert.Equal("Te quedan RD$ 1,000.00 dentro del plan.", same.Effect);
        Assert.Equal("Este gasto usa RD$ 1,000.00 de tu ahorro. ¿Guardar igual?", more.Warning);
    }
}
