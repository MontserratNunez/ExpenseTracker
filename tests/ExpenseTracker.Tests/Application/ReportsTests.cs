using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.CreditCards;
using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Reports;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 24: reports, reconciliation and month close.</summary>
public class ReportsTests
{
    private const int Food = 1;
    private const int Fun = 2;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeBudgetPlanRepository _plans = new();
    private readonly FakeDebtRepository _debts = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 12, 4));
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<CreditCard> _cards = new();
    private readonly FakeRepository<CreditCardBalance> _cardBalances = new();
    private readonly FakeRepository<CreditCardPayment> _cardPayments = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly FakeRepository<AccountAdjustment> _adjustments = new();
    private readonly FakeRepository<MonthClose> _closes = new();
    private readonly FakeRepository<AccountMonthBalance> _snapshots = new();
    private readonly ExpenseService _expenseService;
    private readonly CreditCardService _cardService;
    private readonly AccountBalanceService _balances;
    private readonly MonthlyLedgerService _ledger;
    private readonly ReportService _reports;
    private readonly MonthCloseService _closing;
    private readonly ReconciliationService _reconciliation;
    private readonly AccountMovementService _movements;

    public ReportsTests()
    {
        _expenses = new FakeExpenseRepository(_categories);
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _ = _categories.AddAsync(new Category { Name = "Comida", Color = "#E67E22" });
        _ = _categories.AddAsync(new Category { Name = "Entretenimiento", Color = "#F1C40F" });

        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        var skipped = new FakeRepository<SkippedOccurrence>();
        var recurring = new FakeRecurringExpenseRepository(_categories, skipped);
        var income = new IncomeService(new FakeIncomeSourceRepository(), _incomes, _plans, _accounts, skipped, currency, _dates);
        _ledger = new MonthlyLedgerService(_expenses, recurring, _debts, currency, _dates);
        _expenseService = new ExpenseService(_expenses, _categories, _accounts, _cards, _cardBalances, recurring, currency, _ledger, _dates);
        var budget = new BudgetService(_plans, _categories, _expenses, _ledger, income, _dates);
        _cardService = new CreditCardService(_cards, _cardBalances, _cardPayments, _expenses, _accounts, _categories, currency, _dates);
        _balances = new AccountBalanceService(_accounts, _transfers, _adjustments, _incomes, _expenses, _cardPayments, _debts, _dates);
        var netWorth = new NetWorthService(_accounts, _cardBalances, _balances, _cardService, _debts, currency);
        _reports = new ReportService(_ledger, income, budget, netWorth, _categories, _accounts, _cards, _cardBalances,
            _cardPayments, _expenses, _debts, currency, _dates);
        _closing = new MonthCloseService(_closes, _snapshots, _ledger, income, budget, _plans, netWorth, _balances, _cardService, _dates);
        _movements = new AccountMovementService(_accounts, _transfers, _adjustments, _balances, _dates);
        _reconciliation = new ReconciliationService(_incomes, _expenses, _transfers, _adjustments, _cardPayments,
            new FakeRepository<DebtPayment>(), _debts, _balances, _cardService, _movements);
    }

    private async Task<int> SpendAsync(decimal amount, DateOnly date, int category = Food)
        => (await _expenseService.CreateAsync(new ExpenseInput
        {
            AccountId = FakeAccounts.CashId, Name = "Gasto", Amount = amount, Date = date, CategoryId = category
        })).Id;

    private async Task<decimal> UsedAsync(int year, int month)
        => (await _ledger.GetMonthAsync(year, month)).Where(i => i.Status == LedgerStatus.Spent).Sum(i => i.AmountInBase);

    [Fact]
    public async Task ByCategoryAndByOrigin_AddUpToWhatWasUsed()
    {
        var card = (await _cardService.CreateAsync(new CreditCardInput
        {
            Name = "Visa", StatementDay = 15, DueDay = 5,
            Balances = new List<CreditCardBalanceInput> { new() { Currency = Currency.DOP, CreditLimit = 50_000m, OpeningDate = new DateOnly(2026, 1, 1) } }
        })).Balances[0].Id;
        await SpendAsync(1_000m, new DateOnly(2026, 11, 3));
        await SpendAsync(300m, new DateOnly(2026, 10, 3));
        await _expenseService.CreateAsync(new ExpenseInput
        {
            Name = "Cine", Amount = 500m, Date = new DateOnly(2026, 11, 8), CategoryId = Fun,
            PaymentMethod = PaymentMethod.CreditCard, CreditCardBalanceId = card
        });
        await _cardService.ChargeAsync(new CardChargeInput { CreditCardBalanceId = card, Name = "Interés", Amount = 50m, Date = new DateOnly(2026, 11, 20) });

        var report = await _reports.GetAsync(2026, 11);
        var used = await UsedAsync(2026, 11);

        Assert.Equal(1_550m, used);
        Assert.Equal(used, report.Categories.Sum(c => c.Amount) + report.FinancialCosts.Sum(c => c.Amount));
        Assert.Equal(used, report.Origins.Sum(o => o.Amount));
        Assert.Equal(50m, Assert.Single(report.FinancialCosts).Amount);
        Assert.Equal(700m, report.Categories.Single(c => c.Name == "Comida").Change);
        Assert.Contains(report.Origins, o => o.Name == "Tarjeta Visa (DOP)" && o.Amount == 550m);
    }

    // ---------- Phase 25: figures that must always agree ----------

    private async Task<int> VisaAsync()
        => (await _cardService.CreateAsync(new CreditCardInput
        {
            Name = "Visa", StatementDay = 15, DueDay = 5,
            Balances = new List<CreditCardBalanceInput> { new() { Currency = Currency.DOP, CreditLimit = 50_000m, OpeningBalance = 2_000m, OpeningDate = new DateOnly(2026, 1, 1) } }
        })).Balances[0].Id;

    [Fact]
    public async Task NetWorth_IsAccounts_MinusCards_MinusLoans()
    {
        await VisaAsync();
        await SpendAsync(500m, new DateOnly(2026, 11, 3));

        var row = (await _reports.GetAsync(2026, 11)).NetWorth.Single(r => r.Month == 11);

        Assert.Equal(-500m, row.Accounts);
        Assert.Equal(2_000m, row.Cards);
        Assert.Equal(row.Accounts - row.Cards - row.Loans, row.Total);
    }

    [Fact]
    public async Task PayingACard_ChangesNeitherNetWorth_NorTheSpendingOfTheMonth()
    {
        var card = await VisaAsync();
        await SpendAsync(500m, new DateOnly(2026, 11, 3));
        var before = (await _reports.GetAsync(2026, 11)).NetWorth.Single(r => r.Month == 11).Total;
        var used = await UsedAsync(2026, 11);

        await _cardService.PayAsync(new CreditCardPaymentInput
        {
            CreditCardBalanceId = card, FromAccountId = FakeAccounts.CashId, AmountDebited = 1_500m, Date = new DateOnly(2026, 11, 10)
        });

        Assert.Equal(before, (await _reports.GetAsync(2026, 11)).NetWorth.Single(r => r.Month == 11).Total);
        Assert.Equal(used, await UsedAsync(2026, 11));
    }

    [Fact]
    public async Task ATransfer_DoesNotChangeTheTotalOfTheAccounts()
    {
        var savings = new Account { Name = "Ahorros", Currency = Currency.DOP, OpeningDate = new DateOnly(2026, 1, 1) };
        await _accounts.AddAsync(savings);
        await SpendAsync(500m, new DateOnly(2026, 11, 3));
        var before = (await _balances.GetBalancesAsync()).Values.Sum();

        await _movements.TransferAsync(new TransferInput
        {
            FromAccountId = FakeAccounts.CashId, ToAccountId = savings.Id, AmountFrom = 300m, Date = new DateOnly(2026, 11, 5)
        });

        Assert.Equal(before, (await _balances.GetBalancesAsync()).Values.Sum());
        Assert.Equal(500m, await UsedAsync(2026, 11));
    }

    [Fact]
    public async Task Reconciling_ADifference_CreatesTheExactAdjustment()
    {
        await SpendAsync(1_000m, new DateOnly(2026, 11, 3));

        var amount = await _reconciliation.AdjustAsync(FakeAccounts.CashId, -880.50m, new DateOnly(2026, 11, 30));

        Assert.Equal(119.50m, amount);
        Assert.Equal(-880.50m, (await _reconciliation.GetAccountAsync(FakeAccounts.CashId, new DateOnly(2026, 11, 30))).Calculated);
    }

    [Fact]
    public async Task AMovement_CanBeMarkedAsReconciled()
    {
        await SpendAsync(1_000m, new DateOnly(2026, 11, 3));
        var movement = Assert.Single((await _reconciliation.GetAccountAsync(FakeAccounts.CashId, _dates.Today)).Movements);

        await _reconciliation.SetReconciledAsync(movement.Kind, movement.Id, true);

        Assert.Equal(ReconciliationKind.Expense, movement.Kind);
        Assert.True(_expenses.Items.Single().IsReconciled);
    }

    [Fact]
    public async Task ChangingAClosedMonth_IsDetected_AndUpdatesTheClose()
    {
        var id = await SpendAsync(1_000m, new DateOnly(2026, 11, 3));
        Assert.NotNull(await _closing.GetProposalAsync());
        await _closing.CloseAsync(2026, 11);
        Assert.Null(await _closing.GetProposalAsync());

        var closed = await _closing.GetClosedAsync(new DateOnly(2026, 11, 20), _dates.Today);
        Assert.Equal(new DateOnly(2026, 11, 1), Assert.Single(closed));

        await _closing.ReopenAsync(closed);
        await _expenseService.UpdateAsync(id, new ExpenseInput
        {
            AccountId = FakeAccounts.CashId, Name = "Gasto", Amount = 1_400m, Date = new DateOnly(2026, 11, 3), CategoryId = Food
        });
        var close = Assert.Single(await _closing.ListAsync());

        Assert.True(close.IsReopened);
        Assert.Equal(1_400m, close.Used);
        Assert.Equal(-1_400m, close.NetWorth);
        Assert.Equal(-1_400m, _snapshots.Items.Single(s => s.AccountId == FakeAccounts.CashId).Balance);
    }

    [Fact]
    public async Task TheCurrentMonth_CannotBeClosed()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => _closing.CloseAsync(2026, 12));

    [Fact]
    public void Csv_QuotesCommas_AndNeutralizesFormulas()
    {
        var csv = CsvBuilder.Build(new[] { "Nombre", "Monto" }, new[] { new object?[] { "=1+1", -5.5m }, new object?[] { "a,b", 10m } });

        Assert.Equal("Nombre,Monto\r\n'=1+1,-5.5\r\n\"a,b\",10\r\n", csv);
    }
}
