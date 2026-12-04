using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.DTOs.Settings;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

public class IncomeServiceTests
{
    private readonly FakeIncomeSourceRepository _sources = new();
    private readonly FakeRepository<BudgetAllocation> _allocations = new();
    private readonly FakeRepository<UserSettings> _settings = new();
    private readonly FakeRepository<ExchangeRate> _rates = new();
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly FakeRepository<SkippedOccurrence> _skipped = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();

    private readonly CurrencyService _currency;
    private readonly IncomeService _service;

    public IncomeServiceTests()
    {
        _settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _currency = new CurrencyService(_settings, _rates, _dates);
        _service = new IncomeService(_sources, _incomes, new FakeBudgetPlanRepository(), _accounts, _skipped, _currency, _dates);
    }

    private static IncomeSourceInput Source(string name, decimal amount, DateOnly start, DateOnly? end = null,
        Frequency frequency = Frequency.Monthly, Currency currency = Currency.DOP, bool active = true)
        => new() { Name = name, Amount = amount, StartDate = start, EndDate = end, Frequency = frequency, Currency = currency, IsActive = active };

    private const int UsdAccount = 2;

    private async Task AddUsdAccountAsync()
        => await _accounts.AddAsync(new Account { Name = "Banco USD", AccountType = AccountType.Bank, Currency = Currency.USD, OpeningDate = new DateOnly(2026, 1, 1) });

    // An income arrives in an account: the account decides the currency (the cash account is in pesos).
    private Task AddBonusAsync(decimal amount, DateOnly date, int account = FakeAccounts.CashId)
        => _service.CreateAsync(new IncomeInput { Description = "Bono", Amount = amount, Date = date, AccountId = account });

    [Fact]
    public async Task MonthlyIncome_MatchesEnunciadoExample_65000()
    {
        await _service.CreateSourceAsync(Source("Sueldo trabajo", 50_000m, new DateOnly(2026, 1, 1)));
        await _service.CreateSourceAsync(Source("Sueldo universidad", 10_000m, new DateOnly(2026, 1, 1)));
        await AddBonusAsync(5_000m, new DateOnly(2026, 11, 10));

        var result = await _service.GetMonthlyIncomeAsync(2026, 11);

        Assert.Equal(65_000m, result.Total);
        Assert.Equal(60_000m, result.RecurringTotal);
        Assert.Equal(5_000m, result.OneTimeTotal);
        Assert.Equal(3, result.Lines.Count);
    }

    [Fact]
    public async Task MonthlyIncome_SourceWithPastEndDate_DoesNotCountInLaterMonths()
    {
        await _service.CreateSourceAsync(Source("Contrato", 20_000m, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30)));

        Assert.Equal(20_000m, (await _service.GetMonthlyIncomeAsync(2026, 6)).Total);
        Assert.Equal(0m, (await _service.GetMonthlyIncomeAsync(2026, 7)).Total);
        Assert.Equal(0m, (await _service.GetMonthlyIncomeAsync(2026, 11)).Total);
    }

    [Fact]
    public async Task MonthlyIncome_SourceNotStartedYet_DoesNotCount()
    {
        await _service.CreateSourceAsync(Source("Futuro", 1_000m, new DateOnly(2027, 1, 1)));

        Assert.Equal(0m, (await _service.GetMonthlyIncomeAsync(2026, 11)).Total);
    }

    [Fact]
    public async Task MonthlyIncome_InactiveSource_IsIgnored()
    {
        await _service.CreateSourceAsync(Source("Pausado", 5_000m, new DateOnly(2026, 1, 1), active: false));

        Assert.Equal(0m, (await _service.GetMonthlyIncomeAsync(2026, 11)).Total);
    }

    [Fact]
    public async Task MonthlyIncome_QuincenalSplitsTheMonthInTwoPayments()
    {
        await _service.CreateSourceAsync(Source("Quincena", 1_000m, new DateOnly(2026, 1, 2), frequency: Frequency.Biweekly));

        foreach (var month in new[] { 1, 2, 3 })
        {
            var income = await _service.GetMonthlyIncomeAsync(2026, month);
            Assert.Equal(1_000m, income.Total);
            Assert.Equal(2, income.Lines.Single().Occurrences);
        }

        // 15 and 30; February ends on the 28th.
        Assert.Equal(new[] { 15, 28 }, (await _service.GetOccurrencesAsync(2026, 2)).Select(o => o.Date.Day));
    }

    [Fact]
    public async Task QuincenalPayDays_AreChosenByTheUser()
    {
        var input = Source("Quincena", 1_000m, new DateOnly(2026, 1, 1), frequency: Frequency.Biweekly);
        input.FirstPayDay = 10;
        input.SecondPayDay = 25;
        await _service.CreateSourceAsync(input);

        var occurrences = await _service.GetOccurrencesAsync(2026, 3);

        Assert.Equal(new[] { 10, 25 }, occurrences.Select(o => o.Date.Day));
        Assert.All(occurrences, o => Assert.Equal(500m, o.Amount));
    }

    [Theory]
    [InlineData(0, 15)]
    [InlineData(28, 30)]
    [InlineData(15, 15)]
    [InlineData(15, 32)]
    public async Task QuincenalPayDays_OutOfRange_Throw(int first, int second)
    {
        var input = Source("Quincena", 1_000m, new DateOnly(2026, 1, 1), frequency: Frequency.Biweekly);
        input.FirstPayDay = first;
        input.SecondPayDay = second;

        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateSourceAsync(input));
    }

    [Fact]
    public async Task MonthlyIncome_AnnualSourceOnlyCountsInItsMonth()
    {
        await _service.CreateSourceAsync(Source("Bonificación", 30_000m, new DateOnly(2025, 12, 15), frequency: Frequency.Annual));

        Assert.Equal(30_000m, (await _service.GetMonthlyIncomeAsync(2026, 12)).Total);
        Assert.Equal(0m, (await _service.GetMonthlyIncomeAsync(2026, 11)).Total);
    }

    [Fact]
    public async Task MonthlyIncome_ForeignCurrencySource_IsConvertedToBase()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        await _service.CreateSourceAsync(Source("Freelance", 500m, new DateOnly(2026, 1, 1), currency: Currency.USD));

        var result = await _service.GetMonthlyIncomeAsync(2026, 11);

        Assert.Equal(30_000m, result.Total);
        Assert.Equal(500m, result.Lines.Single().Amount);
    }

    [Fact]
    public async Task Income_StoresAmountInBase_AndListsOnlyThatMonth()
    {
        await AddUsdAccountAsync();
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60.50m });
        await AddBonusAsync(10m, new DateOnly(2026, 11, 5), UsdAccount);
        await AddBonusAsync(100m, new DateOnly(2026, 10, 31));

        var november = await _service.ListAsync(2026, 11);

        var item = Assert.Single(november);
        Assert.Equal(605.00m, item.AmountInBase);
        Assert.Equal(Currency.USD, item.Currency);
        Assert.Equal(UsdAccount, item.AccountId);
    }

    [Fact]
    public async Task Income_InAForeignAccountWithoutRate_ThrowsAndSavesNothing()
    {
        await AddUsdAccountAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => AddBonusAsync(10m, new DateOnly(2026, 11, 5), UsdAccount));

        Assert.Empty(_incomes.Items);
    }

    [Fact]
    public async Task Income_Update_RecalculatesAmountInBase()
    {
        await AddUsdAccountAsync();
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        var created = await _service.CreateAsync(
            new IncomeInput { Description = "Venta", Amount = 10m, AccountId = UsdAccount, Date = new DateOnly(2026, 11, 1) });

        var updated = await _service.UpdateAsync(created.Id,
            new IncomeInput { Description = "Venta", Amount = 20m, AccountId = UsdAccount, Date = new DateOnly(2026, 11, 1) });

        Assert.Equal(1_200m, updated.AmountInBase);
    }

    [Fact]
    public async Task Source_EndBeforeStart_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.CreateSourceAsync(Source("X", 100m, new DateOnly(2026, 5, 1), new DateOnly(2026, 4, 1))));
    }

    [Fact]
    public async Task Source_NonPositiveAmountOrEmptyName_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateSourceAsync(Source("X", 0m, new DateOnly(2026, 1, 1))));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateSourceAsync(Source(" ", 10m, new DateOnly(2026, 1, 1))));
    }

    [Fact]
    public async Task Source_UpdateAndDelete_Work_AndMissingIdThrows()
    {
        // Starts this month, so it never counted in a past one and can be deleted.
        var created = await _service.CreateSourceAsync(Source("Sueldo", 100m, new DateOnly(2026, 11, 1)));

        var updated = await _service.UpdateSourceAsync(created.Id, Source("Sueldo 2", 200m, new DateOnly(2026, 11, 1)));
        Assert.Equal("Sueldo 2", updated.Name);
        Assert.Equal(200m, Assert.Single(_sources.Items.Single().Revisions).Amount);

        await _service.DeleteSourceAsync(created.Id);
        Assert.Empty(_sources.Items);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteSourceAsync(created.Id));
    }

    [Fact]
    public async Task RecurringMonthlyTotal_UsesMonthlyEquivalent_OfCurrentSourcesOnly()
    {
        await _service.CreateSourceAsync(Source("Sueldo", 50_000m, new DateOnly(2026, 1, 1)));
        await _service.CreateSourceAsync(Source("Quincena", 1_200m, new DateOnly(2026, 1, 2), frequency: Frequency.Biweekly)); // the month's amount
        await _service.CreateSourceAsync(Source("Terminado", 9_999m, new DateOnly(2025, 1, 1), new DateOnly(2026, 3, 1)));
        await _service.CreateSourceAsync(Source("Pausado", 9_999m, new DateOnly(2026, 1, 1), active: false));

        Assert.Equal(51_200m, await _service.GetRecurringMonthlyTotalAsync());
    }

    [Fact]
    public async Task Expected_SaysWhichOnesConfirmThemselves()
    {
        var input = Source("Sueldo", 100m, new DateOnly(2026, 11, 25));
        input.DefaultAccountId = FakeAccounts.CashId;
        input.AutoConfirm = true;
        await _service.CreateSourceAsync(input);
        await _service.CreateSourceAsync(Source("Manual", 100m, new DateOnly(2026, 11, 25)));

        var expected = await _service.GetExpectedAsync(2026, 11);

        Assert.True(expected.Single(e => e.Name == "Sueldo").AutoConfirm);
        Assert.False(expected.Single(e => e.Name == "Manual").AutoConfirm);
    }

    [Fact]
    public async Task MonthlyIncome_InvalidMonth_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GetMonthlyIncomeAsync(2026, 13));
    }
}
