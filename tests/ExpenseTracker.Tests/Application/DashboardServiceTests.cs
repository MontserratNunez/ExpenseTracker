using ExpenseTracker.Core.Application.DTOs.Budget;
using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Debts;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Goals;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.DTOs.Settings;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

public class DashboardServiceTests
{
    private const int Food = 1;
    private const int Outings = 2;
    private const int Services = 3;
    private const int Insurance = 4;
    private const int Savings = 5;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeRepository<UserSettings> _settings = new();
    private readonly FakeRepository<ExchangeRate> _rates = new();
    private readonly FakeIncomeSourceRepository _sources = new();
    private readonly FakeRepository<BudgetAllocation> _allocations = new();
    private readonly FakeBudgetPlanRepository _plans = new();
    private readonly FakeRepository<Goal> _goals = new();
    private readonly FakeDebtRepository _debts = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly FakeRepository<SkippedOccurrence> _skipped = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private FakeRecurringExpenseRepository? _recurringFake;
    private FakeRecurringExpenseRepository _recurring => _recurringFake ??= new FakeRecurringExpenseRepository(_categories, _skipped);
    private readonly CurrencyService _currency;
    private readonly IncomeService _income;
    private readonly ExpenseService _expenseService;
    private readonly DebtService _debtService;
    private readonly BudgetService _budget;
    private readonly GoalService _goalService;
    private readonly DashboardService _service;
    private readonly FakeRepository<CreditCard> _cards = new();
    private readonly FakeRepository<CreditCardBalance> _cardBalances = new();
    private readonly FakeRepository<CreditCardPayment> _cardPayments = new();
    private readonly CreditCardService _cardService;
    private readonly PendingConfirmationService _pending;

    public DashboardServiceTests()
    {
        _expenses = new FakeExpenseRepository(_categories);
        _settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _categories.Items.AddRange(new[]
        {
            new Category { Id = Food, Name = "Comida", Color = "#E67E22" },
            new Category { Id = Outings, Name = "Entretenimiento", Color = "#F1C40F" },
            new Category { Id = Services, Name = "Servicios", Color = "#3498DB" },
            new Category { Id = Insurance, Name = "Seguros", Color = "#16A085" },
            new Category { Id = Savings, Name = "Ahorro", Color = "#2E9E5B" },
        });

        _currency = new CurrencyService(_settings, _rates, _dates);
        _income = new IncomeService(_sources, _incomes, _plans, _accounts, _skipped, _currency, _dates);
        var ledger = new MonthlyLedgerService(_expenses, _recurring, _debts, _currency, _dates);
        _expenseService = new ExpenseService(_expenses, _categories, _accounts, _cards, _cardBalances, _recurring, _currency, ledger, _dates);
        _debtService = new DebtService(_debts, FakeAccounts.WithCash(), _currency, _dates);
        _budget = new BudgetService(_plans, _categories, _expenses, ledger, _income, _dates);
        var balances = new AccountBalanceService(_accounts, new FakeRepository<Transfer>(), new FakeRepository<AccountAdjustment>(), _incomes, _expenses, _cardPayments, _debts, _dates);
        _goalService = new GoalService(_goals, new FakeRepository<GoalAccount>(), _accounts, _incomes, _expenses, _debts, ledger, _income, balances, _budget, _currency, _dates);
        var accountService = new AccountService(_accounts, new FakeRepository<Transfer>(), new FakeRepository<AccountAdjustment>(), _incomes, _expenses,
            _cardPayments, _cardBalances, _cards, _debts, _currency, _dates);
        _cardService = new CreditCardService(_cards, _cardBalances, _cardPayments, _expenses, _accounts, _categories, _currency, _dates);
        var projection = new CardProjectionService(_cardService, _cardPayments, _currency, _dates);
        var forecast = new ForecastService(_expenses, _recurring, _debts, _categories, _currency, _budget, _income, projection, ledger, _dates);
        var money = new MoneyTodayService(accountService, balances, _cardService, _debts, _currency, _dates);
        var recurringService = new RecurringExpenseService(_recurring, _expenses, _skipped, _categories, _accounts, _currency, _dates);
        _pending = new PendingConfirmationService(ledger, _income, _expenseService, recurringService, _accounts, _currency, _dates);
        _service = new DashboardService(_income, ledger, _budget, _goalService, forecast, money, _pending, _dates);
    }

    private Task AddIncomeAsync(decimal amount)
        => _income.CreateSourceAsync(new IncomeSourceInput { Name = "Sueldo", Amount = amount, StartDate = new DateOnly(2026, 1, 1) });

    private Task SpendAsync(string name, decimal amount, DateOnly date, int category = Food)
        => _expenseService.CreateAsync(new ExpenseInput { AccountId = FakeAccounts.CashId, Name = name, Amount = amount, Date = date, CategoryId = category });

    private Task AddRecurringAsync(string name, decimal amount, DateOnly start, Frequency frequency, int category,
        Currency currency = Currency.DOP, DateOnly? end = null)
        => _recurring.AddAsync(new RecurringExpense
        {
            Name = name, Amount = amount, StartDate = start, CategoryId = category, Currency = currency,
            Frequency = frequency, EndDate = end, IsActive = true
        });

    // ---------- Pie chart numbers (rule 5.3) ----------

    [Fact]
    public async Task Month_WithEnunciadoData_GreenPlusRedPlusGrayEqualsIncome()
    {
        await AddIncomeAsync(60_000m);
        await _income.CreateAsync(new IncomeInput { Description = "Bono", Amount = 5_000m, AccountId = FakeAccounts.CashId, Date = new DateOnly(2026, 11, 5) });
        await SpendAsync("Supermercado", 4_885.40m, new DateOnly(2026, 11, 3));
        await SpendAsync("Supermercado", 700m, new DateOnly(2026, 11, 10));
        await SpendAsync("Cine", 381.20m, new DateOnly(2026, 11, 12), Outings);
        await AddRecurringAsync("Recibo luz", 1_300m, new DateOnly(2026, 1, 20), Frequency.Monthly, Services);   // pending
        await AddRecurringAsync("Seguro", 20_000m, new DateOnly(2025, 11, 25), Frequency.Annual, Insurance);     // pending

        var dashboard = await _service.GetAsync();

        Assert.Equal(65_000m, dashboard.Income);
        Assert.Equal(5_966.60m, dashboard.Spent);
        Assert.Equal(21_300m, dashboard.Committed);
        Assert.Equal(37_733.40m, dashboard.Available);
        Assert.Equal(dashboard.Income, dashboard.Spent + dashboard.Committed + dashboard.Available);
        Assert.False(dashboard.IsDeficit);
        Assert.Equal(0m, dashboard.DeficitAmount);
    }

    [Fact]
    public async Task Deficit_WhenSpentPlusCommittedExceedIncome_AvailableIsZero()
    {
        await AddIncomeAsync(1_000m);
        await SpendAsync("Compra", 800m, new DateOnly(2026, 11, 3));
        await AddRecurringAsync("Alquiler", 500m, new DateOnly(2026, 1, 25), Frequency.Monthly, Services); // pending

        var dashboard = await _service.GetAsync();

        Assert.True(dashboard.IsDeficit);
        Assert.Equal(0m, dashboard.Available);
        Assert.Equal(300m, dashboard.DeficitAmount);
        Assert.Equal(800m, dashboard.Spent);
        Assert.Equal(500m, dashboard.Committed);
    }

    [Fact]
    public async Task NoIncome_MeansEmptyState()
    {
        var dashboard = await _service.GetAsync();

        Assert.False(dashboard.HasIncome);
        Assert.Equal(0m, dashboard.Available);
        Assert.False(dashboard.IsDeficit);
        Assert.Empty(dashboard.UpcomingPayments);
        Assert.Empty(dashboard.Goals);
        Assert.False(dashboard.HasPlan);
    }

    [Fact]
    public async Task DebtPayments_AndPendingInstallments_FeedSpentAndCommitted()
    {
        await AddIncomeAsync(50_000m);
        var paid = await _debtService.CreateAsync(DebtInput("Prestamo", 10_000m, 2_000m, day: 5));
        await _debtService.RegisterPaymentAsync(paid.Id, new DebtPaymentInput { FromAccountId = FakeAccounts.CashId, Amount = 2_000m, Date = new DateOnly(2026, 11, 5) });
        await _debtService.CreateAsync(DebtInput("Tarjeta", 9_000m, 3_000m, day: 25));

        var dashboard = await _service.GetAsync();

        Assert.Equal(2_000m, dashboard.Spent);
        Assert.Equal(3_000m, dashboard.Committed);
    }

    // ---------- Upcoming payments ----------

    [Fact]
    public async Task Upcoming_ListsRecurringAndInstallmentsWithinSevenDays_InDateOrder()
    {
        await AddIncomeAsync(50_000m);
        await AddRecurringAsync("Internet", 1_500m, new DateOnly(2026, 1, 22), Frequency.Monthly, Services);   // in 4 days
        await AddRecurringAsync("Seguro", 20_000m, new DateOnly(2025, 11, 25), Frequency.Annual, Insurance);   // in exactly 7 days
        await AddRecurringAsync("Gimnasio", 800m, new DateOnly(2026, 1, 26), Frequency.Monthly, Services);     // in 8 days: out
        await AddRecurringAsync("Netflix", 600m, new DateOnly(2026, 1, 15), Frequency.Monthly, Services);      // already happened
        await _debtService.CreateAsync(DebtInput("Tarjeta", 9_000m, 3_000m, day: 20));                        // in 2 days

        var upcoming = (await _service.GetAsync()).UpcomingPayments;

        Assert.Equal(new[] { "Tarjeta", "Internet", "Seguro" }, upcoming.Select(u => u.Name.Replace("Cuota: ", "")));
        Assert.True(upcoming[0].IsDebt);
        Assert.Equal(3_000m, upcoming[0].Amount);
        Assert.All(upcoming, u => Assert.False(u.IsOverdue));
    }

    [Fact]
    public async Task Upcoming_ReachesIntoNextMonth_NearTheEndOfTheMonth()
    {
        _dates.Today = new DateOnly(2026, 11, 28);
        await AddRecurringAsync("Alquiler", 15_000m, new DateOnly(2026, 1, 3), Frequency.Monthly, Services); // Dec 3

        var upcoming = (await _service.GetAsync()).UpcomingPayments;

        var item = Assert.Single(upcoming);
        Assert.Equal(new DateOnly(2026, 12, 3), item.Date);
    }

    [Fact]
    public async Task Upcoming_FlagsAnOverdueInstallment()
    {
        await _debtService.CreateAsync(DebtInput("Prestamo", 10_000m, 2_000m, day: 5)); // due Nov 5, unpaid

        var item = Assert.Single((await _service.GetAsync()).UpcomingPayments);

        Assert.True(item.IsOverdue);
        Assert.True(item.IsDebt);
        Assert.NotNull(item.DebtId);
    }

    [Fact]
    public async Task Upcoming_IgnoresOneTimeExpensesAndAlreadyPaidInstallments()
    {
        var debt = await _debtService.CreateAsync(DebtInput("Prestamo", 10_000m, 2_000m, day: 20));
        await _debtService.RegisterPaymentAsync(debt.Id, new DebtPaymentInput { FromAccountId = FakeAccounts.CashId, Amount = 2_000m, Date = new DateOnly(2026, 11, 10) });
        await SpendAsync("Cena", 900m, new DateOnly(2026, 11, 19));

        Assert.Empty((await _service.GetAsync()).UpcomingPayments);
    }

    // ---------- Plan highlights ----------

    [Fact]
    public async Task PlanHighlights_AreTheThreeCategoriesClosestToTheirLimit()
    {
        await AddIncomeAsync(100_000m);
        foreach (var (category, assigned) in new[] { (Food, 10_000m), (Outings, 10_000m), (Services, 10_000m), (Insurance, 10_000m) })
            _plans.Allocate(category, assigned);

        await SpendAsync("Super", 9_000m, new DateOnly(2026, 11, 2), Food);        // ~ 50,000 estimated
        await SpendAsync("Cine", 3_000m, new DateOnly(2026, 11, 2), Outings);      // ~ 16,700
        await SpendAsync("Taller", 600m, new DateOnly(2026, 11, 2), Services);     // ~ 1,000
        await SpendAsync("Poliza", 100m, new DateOnly(2026, 11, 2), Insurance);    // lowest

        var dashboard = await _service.GetAsync();

        Assert.True(dashboard.HasPlan);
        Assert.Equal(new[] { Food, Outings, Services }, dashboard.PlanHighlights.Select(c => c.CategoryId));
    }

    [Fact]
    public async Task PlanHighlights_EmptyWithoutAPlan()
    {
        await SpendAsync("Super", 100m, new DateOnly(2026, 11, 2));

        var dashboard = await _service.GetAsync();

        Assert.False(dashboard.HasPlan);
        Assert.Empty(dashboard.PlanHighlights);
    }

    // ---------- Goals and forecast ----------

    [Fact]
    public async Task Goals_ListNameAndPercent()
    {
        await _goalService.CreateAsync(new GoalInput
        {
            Name = "Ahorro anual", TargetAmount = 200_000m, Period = GoalPeriod.Annual, Year = 2026
        });
        await _incomes.AddAsync(new Income { AccountId = FakeAccounts.CashId, Amount = 45_000m, AmountInBase = 45_000m, Date = new DateOnly(2026, 3, 1) });

        var goal = Assert.Single((await _service.GetAsync()).Goals);

        Assert.Equal("Ahorro anual", goal.Name);
        Assert.Equal(22.5m, goal.ProgressPercent);
    }

    [Fact]
    public async Task NextMonthEstimate_ComesFromTheForecast()
    {
        await AddRecurringAsync("Luz", 1_300m, new DateOnly(2026, 1, 20), Frequency.Monthly, Services);

        Assert.Equal(1_300m, (await _service.GetAsync()).NextMonthEstimate);
    }

    // ---------- Savings reserve and real money ----------

    private async Task<int> AddCardAsync()
        => (await _cardService.CreateAsync(new CreditCardInput
        {
            Name = "Visa Banco X", Issuer = "Banco X", StatementDay = 15, DueDay = 20,
            Balances = new List<CreditCardBalanceInput>
            {
                new() { Currency = Currency.DOP, CreditLimit = 50_000m, OpeningDate = new DateOnly(2026, 1, 1) }
            }
        })).Balances[0].Id;

    private Task BuyWithCardAsync(int balanceId, decimal amount, DateOnly date)
        => _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Compra", Amount = amount, CategoryId = Food, Date = date,
            PaymentMethod = PaymentMethod.CreditCard, CreditCardBalanceId = balanceId
        });

    private async Task PlanWithReserveAsync(decimal income, decimal reserve)
    {
        await AddIncomeAsync(income);
        _plans.Allocate(Food, 1_000m);
        var plan = _plans.Items.Single();
        plan.SavingsValue = reserve;
    }

    [Fact]
    public async Task Reserve_CanSpendOnlyWhatDoesNotTouchTheSavings()
    {
        await PlanWithReserveAsync(30_000m, 5_000m);
        await SpendAsync("Gastos", 24_000m, new DateOnly(2026, 11, 3));

        var dashboard = await _service.GetAsync();

        Assert.Equal(1_000m, dashboard.Free);
        Assert.Equal(5_000m, dashboard.ReserveLeft);
        Assert.Equal(0m, dashboard.UsedSavings);
        Assert.Equal(dashboard.Income, dashboard.Spent + dashboard.Committed + dashboard.Free + dashboard.ReserveLeft);
    }

    [Fact]
    public async Task Reserve_ShrinksWhenTheSpendingReachesIt()
    {
        await PlanWithReserveAsync(30_000m, 5_000m);
        await SpendAsync("Gastos", 28_000m, new DateOnly(2026, 11, 3));

        var dashboard = await _service.GetAsync();

        Assert.Equal(0m, dashboard.Free);
        Assert.Equal(3_000m, dashboard.UsedSavings);
        Assert.Equal(2_000m, dashboard.ReserveLeft);
        Assert.Equal(dashboard.Income, dashboard.Spent + dashboard.Committed + dashboard.Free + dashboard.ReserveLeft);
    }

    [Fact]
    public async Task CardPurchase_RaisesSpentAndDebt_AndPayingTheCardKeepsTheRealAvailable()
    {
        var card = await AddCardAsync();
        var before = (await _service.GetAsync()).Money!;

        await BuyWithCardAsync(card, 3_000m, new DateOnly(2026, 11, 3));
        var bought = await _service.GetAsync();

        Assert.Equal(3_000m, bought.Spent);
        Assert.Equal(3_000m, bought.Money!.CardDebt);
        Assert.Equal(before.RealAvailable - 3_000m, bought.Money.RealAvailable);

        await _cardService.PayAsync(new CreditCardPaymentInput
        {
            CreditCardBalanceId = card, FromAccountId = FakeAccounts.CashId, AmountDebited = 3_000m, Date = new DateOnly(2026, 11, 17)
        });
        var paid = await _service.GetAsync();

        Assert.Equal(0m, paid.Money!.CardDebt);
        Assert.Equal(bought.Money.RealAvailable, paid.Money.RealAvailable);
        Assert.Equal(3_000m, paid.Spent);
    }

    [Fact]
    public async Task Money_SplitsTheCardDebt_AndAnnouncesTheStatement()
    {
        var card = await AddCardAsync();
        await BuyWithCardAsync(card, 2_000m, new DateOnly(2026, 11, 3));    // in the statement of the 15th
        await BuyWithCardAsync(card, 500m, new DateOnly(2026, 11, 17));     // cycle in course

        var dashboard = await _service.GetAsync();

        Assert.Equal(2_500m, dashboard.Money!.CardDebt);
        Assert.Equal(2_000m, dashboard.Money.CardAtCut);
        Assert.Equal(500m, dashboard.Money.CardCycle);
        var statement = Assert.Single(dashboard.UpcomingPayments, u => u.CardId is not null);
        Assert.Equal(new DateOnly(2026, 11, 20), statement.Date);
        Assert.Equal(2_000m, statement.Amount);
    }

    [Fact]
    public async Task Commitments_IgnoreWhatWillBePaidWithCard()
    {
        await AddRecurringAsync("Luz", 1_300m, new DateOnly(2026, 1, 20), Frequency.Monthly, Services);
        await _recurring.AddAsync(new RecurringExpense
        {
            Name = "Netflix", Amount = 600m, StartDate = new DateOnly(2026, 1, 25), CategoryId = Services,
            Frequency = Frequency.Monthly, IsActive = true, Currency = Currency.DOP, DefaultPaymentMethod = PaymentMethod.CreditCard
        });

        var dashboard = await _service.GetAsync();

        Assert.Equal(1_900m, dashboard.Committed);
        Assert.Equal(1_300m, dashboard.Money!.Commitments);
    }

    [Fact]
    public async Task ToConfirm_ConfirmsWithTheUsualAccount()
    {
        await _recurring.AddAsync(new RecurringExpense
        {
            Name = "Agua", Amount = 400m, Currency = Currency.DOP, StartDate = new DateOnly(2026, 11, 10), CategoryId = Services,
            Frequency = Frequency.Monthly, IsActive = true,
            DefaultPaymentMethod = PaymentMethod.Cash, DefaultAccountId = FakeAccounts.CashId
        });
        var item = Assert.Single((await _service.GetAsync()).ToConfirm);

        await _pending.ConfirmAsync(item);

        var dashboard = await _service.GetAsync();
        Assert.Empty(dashboard.ToConfirm);
        Assert.Equal(400m, dashboard.Spent);
    }

    [Fact]
    public async Task ToConfirm_WithoutAUsualAccount_AsksToConfirmItInItsPage()
    {
        await AddRecurringAsync("Agua", 400m, new DateOnly(2026, 11, 10), Frequency.Monthly, Services);
        var item = Assert.Single((await _service.GetAsync()).ToConfirm);

        Assert.Null(item.AccountId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _pending.ConfirmAsync(item));

        Assert.Contains("Gastos", error.Message);
    }

    private static DebtInput DebtInput(string name, decimal original, decimal installment, int day) => new()
    {
        Name = name, DebtType = DebtType.Loan, OriginalAmount = original, MonthlyPayment = installment,
        PaymentDay = day, StartDate = new DateOnly(2026, 1, 1)
    };
}
