using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 23: consumption against cash flow.</summary>
public class CashFlowServiceTests
{
    private const int Food = 1;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeBudgetPlanRepository _plans = new();
    private readonly FakeDebtRepository _debts = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<CreditCard> _cards = new();
    private readonly FakeRepository<CreditCardBalance> _balances = new();
    private readonly FakeRepository<CreditCardPayment> _payments = new();
    private readonly IncomeService _income;
    private readonly ExpenseService _expenseService;
    private readonly CreditCardService _cardService;
    private readonly ForecastService _forecast;
    private readonly CashFlowService _flow;

    public CashFlowServiceTests()
    {
        _expenses = new FakeExpenseRepository(_categories);
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _categories.Items.Add(new Category { Id = Food, Name = "Comida", Color = "#E67E22" });

        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        var skipped = new FakeRepository<SkippedOccurrence>();
        var recurring = new FakeRecurringExpenseRepository(_categories, skipped);
        _income = new IncomeService(new FakeIncomeSourceRepository(), _incomes, _plans, _accounts, skipped, currency, _dates);
        var ledger = new MonthlyLedgerService(_expenses, recurring, _debts, currency, _dates);
        _expenseService = new ExpenseService(_expenses, _categories, _accounts, _cards, _balances, recurring, currency, ledger, _dates);
        var budget = new BudgetService(_plans, _categories, _expenses, ledger, _income, _dates);
        _cardService = new CreditCardService(_cards, _balances, _payments, _expenses, _accounts, _categories, currency, _dates);
        var projection = new CardProjectionService(_cardService, _payments, currency, _dates);
        _forecast = new ForecastService(_expenses, recurring, _debts, _categories, currency, budget, _income, projection, ledger, _dates);
        var accountService = new AccountService(_accounts, new FakeRepository<Transfer>(), new FakeRepository<AccountAdjustment>(), _incomes, _expenses,
            _payments, _balances, _cards, _debts, currency, _dates);
        _flow = new CashFlowService(_forecast, projection, accountService, _income, _incomes, ledger, _debts, currency, _dates);
    }

    private Task SpendAsync(decimal amount, DateOnly date, bool extraordinary = false)
        => _expenseService.CreateAsync(new ExpenseInput
        {
            AccountId = FakeAccounts.CashId, Name = "Gasto", Amount = amount, Date = date, CategoryId = Food,
            IsExtraordinary = extraordinary
        });

    private async Task<int> CardAsync(decimal? rate = null)
        => (await _cardService.CreateAsync(new CreditCardInput
        {
            Name = "Visa", StatementDay = 15, DueDay = 5,
            Balances = new List<CreditCardBalanceInput>
            {
                new() { Currency = Currency.DOP, CreditLimit = 100_000m, OpeningDate = new DateOnly(2026, 1, 1), AnnualInterestRate = rate }
            }
        })).Balances[0].Id;

    private Task BuyAsync(int balanceId, decimal amount, DateOnly date)
        => _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Compra", Amount = amount, Date = date, CategoryId = Food,
            PaymentMethod = PaymentMethod.CreditCard, CreditCardBalanceId = balanceId
        });

    [Fact]
    public async Task AnExtraordinaryExpense_DoesNotChangeTheVariables()
    {
        await SpendAsync(1_000m, new DateOnly(2026, 10, 10));
        var before = (await _forecast.GetNextMonthAsync()).VariablesTotal;

        await SpendAsync(40_000m, new DateOnly(2026, 10, 12), extraordinary: true);

        Assert.Equal(before, (await _forecast.GetNextMonthAsync()).VariablesTotal);
    }

    [Fact]
    public async Task AnUnusualMonth_WeighsLess_WithTheMedian()
    {
        await SpendAsync(1_000m, new DateOnly(2026, 8, 10));
        await SpendAsync(20_000m, new DateOnly(2026, 9, 10));
        await SpendAsync(1_200m, new DateOnly(2026, 10, 10));

        Assert.Equal(1_200m, (await _forecast.GetNextMonthAsync()).VariablesTotal);
    }

    [Fact]
    public async Task ACardPurchaseOfNovember_IsPaidInTheFlowOfDecember()
    {
        var card = await CardAsync();
        await BuyAsync(card, 3_000m, new DateOnly(2026, 11, 3));

        var flow = await _flow.GetAsync();

        Assert.Equal(0m, flow.Months[0].CardPayments);
        Assert.Equal(3_000m, flow.Months[1].CardPayments);   // due 5 December
        Assert.Equal(0m, flow.Months[2].CardPayments);
    }

    [Fact]
    public async Task VariablesPaidByCard_LeaveTheAccountsOnlyWhenTheStatementIsPaid()
    {
        var card = await CardAsync();
        await BuyAsync(card, 3_100m, new DateOnly(2026, 10, 10));

        var flow = await _flow.GetAsync();
        var february = flow.Months.Single(m => m.Year == 2027 && m.Month == 2);   // cycle of 16 Dec to 15 Jan

        Assert.Equal(0m, february.Expenses);
        Assert.InRange(february.CardPayments, 3_099m, 3_101m);
    }

    [Fact]
    public async Task EachMonth_StartsWhereTheOneBeforeEnded()
    {
        await _income.CreateSourceAsync(new IncomeSourceInput { Name = "Sueldo", Amount = 1_000m, StartDate = new DateOnly(2026, 12, 1) });
        await SpendAsync(3_000m, new DateOnly(2026, 10, 10));

        var flow = await _flow.GetAsync();

        Assert.Equal(14, flow.Months.Count);   // November 2026 to December 2027
        Assert.Equal(flow.StartBalance, flow.Months[0].Opening);
        for (var i = 1; i < flow.Months.Count; i++)
            Assert.Equal(flow.Months[i - 1].Closing, flow.Months[i].Opening);
        Assert.All(flow.Months, m => Assert.Equal(m.Opening + m.Income - m.Outflows, m.Closing));
        Assert.NotNull(flow.FirstNegative);
    }

    [Fact]
    public async Task APartlyPaidCard_AddsInterestToTheConsumption()
    {
        var card = await CardAsync(rate: 60m);
        await BuyAsync(card, 10_000m, new DateOnly(2026, 9, 1));
        await _cardService.PayAsync(new CreditCardPaymentInput
        {
            CreditCardBalanceId = card, FromAccountId = FakeAccounts.CashId, AmountDebited = 1_000m, Date = new DateOnly(2026, 10, 1)
        });

        var next = await _forecast.GetNextMonthAsync();

        Assert.True(next.FinancialCostsTotal > 0);
        Assert.Equal(next.TotalExpenses, next.RecurringTotal + next.DebtsTotal + next.VariablesTotal + next.FinancialCostsTotal);
    }

    [Fact]
    public async Task APlanInForceFromJanuary_IsTheReferenceOfNextYear()
    {
        _plans.Allocate(Food, 10_000m);
        _plans.Items.Single().EffectiveFrom = new DateOnly(2027, 1, 1);
        await SpendAsync(1_000m, new DateOnly(2026, 10, 10));

        var year = await _forecast.GetNextYearAsync();
        var month = await _forecast.GetNextMonthAsync();   // December: the plan is not in force yet

        var food = Assert.Single(year.CategoryItems);
        Assert.Equal(12_000m, food.Amount);
        Assert.Equal(120_000m, food.PlanAmount);
        Assert.Null(Assert.Single(month.CategoryItems).PlanAmount);
    }
}
