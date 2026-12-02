using ExpenseTracker.Core.Application.DTOs.Goals;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

public class GoalServiceTests
{
    private const int Food = 1;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeRepository<UserSettings> _settings = new();
    private readonly FakeRepository<ExchangeRate> _rates = new();
    private readonly FakeIncomeSourceRepository _sources = new();
    private readonly FakeBudgetPlanRepository _plans = new();
    private readonly FakeRepository<Goal> _goals = new();
    private readonly FakeRepository<GoalAccount> _links = new();
    private readonly FakeDebtRepository _debts = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FixedDateProvider _dates = new(new DateOnly(2027, 6, 30));
    private readonly FakeRepository<SkippedOccurrence> _skipped = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly BudgetPlanService _planService;
    private readonly GoalService _service;

    public GoalServiceTests()
    {
        _expenses = new FakeExpenseRepository(_categories);
        _settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _categories.Items.Add(new Category { Id = Food, Name = "Comida", Color = "#E67E22" });

        var currency = new CurrencyService(_settings, _rates, _dates);
        var income = new IncomeService(_sources, _incomes, _plans, _accounts, _skipped, currency, _dates);
        var ledger = new MonthlyLedgerService(_expenses, new FakeRecurringExpenseRepository(_categories, _skipped), _debts, currency, _dates);
        var budget = new BudgetService(_plans, _categories, _expenses, ledger, income, _dates);
        var balances = new AccountBalanceService(_accounts, _transfers, new FakeRepository<AccountAdjustment>(), _incomes, _expenses, new FakeRepository<CreditCardPayment>(), _debts, _dates);
        _planService = new BudgetPlanService(_plans, _categories, new FakeRepository<IncomeSource>(), income, _dates);
        _service = new GoalService(_goals, _links, _accounts, _incomes, _expenses, _debts, ledger, income, balances, budget, currency, _dates);
    }

    // ---------- Helpers ----------

    private async Task<int> AccountAsync(decimal opening, AccountPurpose purpose = AccountPurpose.Savings, Currency currency = Currency.DOP)
    {
        var account = new Account
        {
            Name = $"Cuenta {_accounts.Items.Count}", AccountType = AccountType.Bank, Purpose = purpose,
            Currency = currency, OpeningBalance = opening, OpeningDate = new DateOnly(2027, 1, 1)
        };
        await _accounts.AddAsync(account);
        return account.Id;
    }

    private Task MoveAsync(int from, int to, decimal amount, DateOnly date)
        => _transfers.AddAsync(new Transfer { FromAccountId = from, ToAccountId = to, AmountFrom = amount, AmountTo = amount, Date = date });

    private Task EarnAsync(decimal amount, DateOnly date)
        => _incomes.AddAsync(new Income { AccountId = FakeAccounts.CashId, Amount = amount, AmountInBase = amount, Date = date });

    private Task SpendAsync(decimal amount, DateOnly date, int account = FakeAccounts.CashId)
        => _expenses.AddAsync(new Expense { Name = "Gasto", AccountId = account, CategoryId = Food, Amount = amount, AmountInBase = amount, Date = date });

    private static GoalInput Annual(params int[] accounts) => new()
    {
        Name = "Ahorro de 200,000 anualmente", TargetAmount = 200_000m, Period = GoalPeriod.Annual, Year = 2027,
        TrackingMode = accounts.Length > 0 ? GoalTrackingMode.AccountBalance : GoalTrackingMode.MonthlySavings,
        AccountIds = accounts.ToList()
    };

    private async Task<GoalStatusDto> StatusAsync() => Assert.Single(await _service.GetGoalsStatusAsync());

    private Task PlanWithReserveAsync(decimal reserve)
        => _plans.AddAsync(new BudgetPlan { Name = "Plan 2027", EffectiveFrom = new DateOnly(2027, 1, 1), SavingsValue = reserve });

    /// <summary>The example of phase 21: the account starts the year with 40,000 and has 120,000 on June 30.</summary>
    private async Task<int> ExampleAsync()
    {
        var savings = await AccountAsync(40_000m);
        await MoveAsync(FakeAccounts.CashId, savings, 80_000m, new DateOnly(2027, 3, 15));
        await _service.CreateAsync(Annual(savings));
        return savings;
    }

    // ---------- Account balance ----------

    [Fact]
    public async Task AccountBalance_CountsTheGrowthOfTheLinkedAccounts()
    {
        await ExampleAsync();

        var status = await StatusAsync();

        Assert.Equal(80_000m, status.Progress);
        Assert.Equal(40m, status.ProgressPercent);
        Assert.Equal(120_000m, status.Remaining);
        Assert.Equal(6, status.RemainingMonths);
        Assert.Equal(20_000m, status.RequiredMonthly);
        Assert.Equal(GoalState.Behind, status.State);
        Assert.Single(status.Goal.AccountNames);
    }

    [Fact]
    public async Task AccountBalance_SpendingFromTheAccountLowersTheProgress()
    {
        var savings = await ExampleAsync();

        await SpendAsync(30_000m, new DateOnly(2027, 5, 1), savings);

        Assert.Equal(50_000m, (await StatusAsync()).Progress);
    }

    [Fact]
    public async Task AccountBalance_IgnoresWhatMovedBeforeThePeriod_AndCanBeNegative()
    {
        _dates.Today = new DateOnly(2028, 2, 1);
        var savings = await AccountAsync(0m);
        await MoveAsync(FakeAccounts.CashId, savings, 50_000m, new DateOnly(2027, 12, 31));
        await MoveAsync(savings, FakeAccounts.CashId, 10_000m, new DateOnly(2028, 1, 1));
        var input = Annual(savings);
        input.Year = 2028;
        await _service.CreateAsync(input);

        var status = await StatusAsync();

        Assert.Equal(-10_000m, status.Progress);
        Assert.Equal(210_000m, status.Remaining);
    }

    [Fact]
    public async Task AccountBalance_ForeignAccount_ConvertsTheGrowth()
    {
        await _rates.AddAsync(new ExchangeRate { Currency = Currency.USD, RateToBase = 60m, EffectiveFrom = new DateOnly(2027, 1, 1) });
        var dollars = await AccountAsync(1_000m, currency: Currency.USD);
        await _transfers.AddAsync(new Transfer { FromAccountId = FakeAccounts.CashId, ToAccountId = dollars, AmountFrom = 6_000m, AmountTo = 100m, Date = new DateOnly(2027, 2, 1) });
        await _service.CreateAsync(Annual(dollars));

        Assert.Equal(6_000m, (await StatusAsync()).Progress);
    }

    // ---------- Monthly savings ----------

    [Fact]
    public async Task MonthlySavings_AddsEveryMonth_AndADeficitSubtracts()
    {
        await _service.CreateAsync(Annual());
        await EarnAsync(50_000m, new DateOnly(2027, 1, 5));
        await SpendAsync(30_000m, new DateOnly(2027, 1, 6));      // +20,000
        await SpendAsync(5_000m, new DateOnly(2027, 2, 6));       // -5,000
        await EarnAsync(10_000m, new DateOnly(2027, 6, 1));       // +10,000, the current month
        await EarnAsync(99_000m, new DateOnly(2026, 12, 31));     // before the period

        Assert.Equal(25_000m, (await StatusAsync()).Progress);
    }

    // ---------- Plan reserve ----------

    [Fact]
    public async Task Plan_ReserveBelowTheNeed_IsAdjustedFromNextMonthOnly()
    {
        await ExampleAsync();
        await PlanWithReserveAsync(15_000m);
        var before = await StatusAsync();
        Assert.True(before.PlanBelowRequired);
        Assert.Equal(15_000m, before.PlannedMonthly);
        Assert.Equal(20_000m, before.SuggestedReserve);

        await _planService.SetReserveFromNextMonthAsync(before.SuggestedReserve);

        var plans = (await _plans.GetAllWithAllocationsAsync()).OrderBy(p => p.EffectiveFrom).ToList();
        Assert.Equal(2, plans.Count);
        Assert.Equal(15_000m, plans[0].SavingsValue);
        Assert.Equal(new DateOnly(2027, 6, 30), plans[0].EffectiveTo);
        Assert.Equal(20_000m, plans[1].SavingsValue);
        Assert.Equal(new DateOnly(2027, 7, 1), plans[1].EffectiveFrom);
        Assert.False((await StatusAsync()).PlanBelowRequired);
    }

    [Fact]
    public async Task Plan_WithoutAPlan_ThereIsNothingToAdjust()
    {
        await ExampleAsync();

        Assert.False((await StatusAsync()).PlanBelowRequired);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _planService.SetReserveFromNextMonthAsync(20_000m));
    }

    // ---------- States and periods ----------

    [Fact]
    public async Task States_CompletedNotStartedAndMissed()
    {
        var done = Annual(); done.Name = "Lograda"; done.TargetAmount = 1_000m;
        var future = Annual(); future.Name = "Futura"; future.Year = 2028;
        var past = Annual(); past.Name = "Pasada"; past.Year = 2026;
        foreach (var input in new[] { done, future, past })
            await _service.CreateAsync(input);
        await EarnAsync(5_000m, new DateOnly(2027, 6, 1));

        var states = (await _service.GetGoalsStatusAsync()).ToDictionary(s => s.Goal.Name, s => s.State);

        Assert.Equal(GoalState.Completed, states["Lograda"]);
        Assert.Equal(GoalState.NotStarted, states["Futura"]);
        Assert.Equal(GoalState.Missed, states["Pasada"]);
    }

    [Fact]
    public async Task Monthly_RestartsEveryMonth()
    {
        await _service.CreateAsync(new GoalInput { Name = "Mensual", TargetAmount = 10_000m, Period = GoalPeriod.Monthly });
        await EarnAsync(4_000m, new DateOnly(2027, 5, 15));
        await EarnAsync(2_500m, new DateOnly(2027, 6, 5));

        Assert.Equal(2_500m, (await StatusAsync()).Progress);
    }

    // ---------- CRUD and validation ----------

    [Fact]
    public async Task Create_InvalidInput_Throws()
    {
        var operating = await AccountAsync(0m, AccountPurpose.Operating);
        var noName = Annual(); noName.Name = " ";
        var noTarget = Annual(); noTarget.TargetAmount = 0m;
        var noAccount = Annual(); noAccount.TrackingMode = GoalTrackingMode.AccountBalance;

        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(noName));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(noTarget));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(noAccount));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(Annual(operating)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(Annual(99)));
    }

    [Fact]
    public async Task Update_ReplacesTheLinks_AndDeleteRemovesThem()
    {
        var first = await AccountAsync(0m);
        var second = await AccountAsync(0m);
        var goal = await _service.CreateAsync(Annual(first));

        await _service.UpdateAsync(goal.Id, Annual(second));
        Assert.Equal(new[] { second }, (await _service.GetByIdAsync(goal.Id))!.AccountIds);

        await _service.DeleteAsync(goal.Id);
        Assert.Empty(_links.Items);
        Assert.Null(await _service.GetByIdAsync(goal.Id));
    }
}
