using ExpenseTracker.Core.Application.DTOs.Expenses;
using ExpenseTracker.Core.Application.DTOs.Settings;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

public class ExpenseServiceTests
{
    private const int Food = 1;
    private const int Leisure = 2;
    private const int Subscriptions = 3;
    private const int Services = 4;
    private const int Insurance = 5;

    private readonly FakeRepository<Category> _categories = new();
    private readonly FakeRepository<UserSettings> _settings = new();
    private readonly FakeRepository<ExchangeRate> _rates = new();
    private readonly FakeExpenseRepository _expenses;
    private readonly FakeDebtRepository _debts = new();
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 18));
    private readonly FakeRepository<SkippedOccurrence> _skipped = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FakeRepository<Income> _incomes = new();
    private FakeRecurringExpenseRepository? _recurringFake;
    private FakeRecurringExpenseRepository _recurring => _recurringFake ??= new FakeRecurringExpenseRepository(_categories, _skipped);
    private readonly CurrencyService _currency;
    private readonly ExpenseService _service;
    private readonly RecurringExpenseService _templates;

    public ExpenseServiceTests()
    {
        _expenses = new FakeExpenseRepository(_categories);
        _settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _categories.Items.AddRange(new[]
        {
            new Category { Id = Food, Name = "Comida", Color = "#E67E22" },
            new Category { Id = Leisure, Name = "Entretenimiento", Color = "#F1C40F" },
            new Category { Id = Subscriptions, Name = "Suscripciones", Color = "#34495E" },
            new Category { Id = Services, Name = "Servicios", Color = "#3498DB" },
            new Category { Id = Insurance, Name = "Seguros", Color = "#16A085" },
        });

        _currency = new CurrencyService(_settings, _rates, _dates);
        var ledger = new MonthlyLedgerService(_expenses, _recurring, _debts, _currency, _dates);
        _service = new ExpenseService(_expenses, _categories, _accounts, new FakeRepository<CreditCard>(), new FakeRepository<CreditCardBalance>(), _recurring, _currency, ledger, _dates);
        _templates = new RecurringExpenseService(_recurring, _expenses, _skipped, _categories, _accounts, _currency, _dates);
    }

    private static ExpenseInput Spend(string name, decimal amount, DateOnly date, int category = Food, Currency currency = Currency.DOP)
        => new() { AccountId = FakeAccounts.CashId, Name = name, Amount = amount, Date = date, CategoryId = category, Currency = currency };

    private Task AddTemplateAsync(string name, decimal amount, DateOnly start, Frequency frequency, int category,
        Currency currency = Currency.DOP, DateOnly? end = null)
        => _templates.CreateAsync(new RecurringExpenseInput
        {
            Name = name, Amount = amount, StartDate = start, Frequency = frequency, CategoryId = category, Currency = currency, EndDate = end
        });

    /// <summary>Confirms the occurrence of a template, as the confirm form does.</summary>
    private Task<ExpenseDto> ConfirmAsync(int templateId, string name, decimal amount, DateOnly occurrence, DateOnly? paidOn = null,
        int category = Food, Currency currency = Currency.DOP)
    {
        var input = Spend(name, amount, paidOn ?? occurrence, category, currency);
        input.RecurringExpenseId = templateId;
        input.OccurrenceDate = occurrence;
        return _service.CreateAsync(input);
    }

    /// <summary>The seven movements of the enunciado in November 2026: four real expenses and three expected ones.</summary>
    private async Task SeedEnunciadoAsync()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60.50m });

        await _service.CreateAsync(Spend("Supermercado", 4_885.40m, new DateOnly(2026, 11, 3)));
        await AddTemplateAsync("Netflix", 10m, new DateOnly(2026, 1, 15), Frequency.Monthly, Subscriptions, Currency.USD);
        await _service.CreateAsync(Spend("Supermercado", 700m, new DateOnly(2026, 11, 10)));
        await AddTemplateAsync("Recibo luz", 1_300m, new DateOnly(2026, 1, 20), Frequency.Monthly, Services);
        await _service.CreateAsync(Spend("Ticket cine", 381.20m, new DateOnly(2026, 11, 12), Leisure));
        await _service.CreateAsync(Spend("Combo palomitas", 400m, new DateOnly(2026, 11, 12), Leisure));
        await AddTemplateAsync("Seguro", 20_000m, new DateOnly(2025, 11, 25), Frequency.Annual, Insurance);
    }

    // ---------- The month: real expenses and expected occurrences ----------

    [Fact]
    public async Task Month_WithEnunciadoData_ShowsSevenItemsAndCorrectTotals()
    {
        await SeedEnunciadoAsync();

        var month = await _service.GetMonthAsync(2026, 11);

        Assert.Equal(7, month.Items.Count);
        // Spent is what really happened: only the four real expenses.
        Assert.Equal(6_366.60m, month.TotalSpent);
        // Everything that is only expected counts as pending: Netflix (605.00), the light and the insurance.
        Assert.Equal(21_905m, month.TotalPending);
    }

    [Fact]
    public async Task Occurrences_AreScheduledBeforeTheirDate_AndToConfirmFromIt()
    {
        await SeedEnunciadoAsync();

        var items = (await _service.GetMonthAsync(2026, 11)).Items;

        Assert.Equal(OccurrenceState.ToConfirm, items.Single(i => i.Name == "Netflix").State);   // Nov 15, today is Nov 18
        Assert.Equal(OccurrenceState.Scheduled, items.Single(i => i.Name == "Recibo luz").State);
        Assert.Equal(OccurrenceState.Scheduled, items.Single(i => i.Name == "Seguro").State);
        Assert.All(items.Where(i => i.IsExpected), i => Assert.Equal(LedgerStatus.Pending, i.Status));
        Assert.All(items.Where(i => !i.IsExpected), i => Assert.Equal(LedgerStatus.Spent, i.Status));
    }

    [Fact]
    public async Task Month_ForeignCurrencyOccurrence_ShowsOriginalAndConvertedAmount()
    {
        await SeedEnunciadoAsync();

        var netflix = (await _service.GetMonthAsync(2026, 11)).Items.Single(i => i.Name == "Netflix");

        Assert.Equal(10m, netflix.Amount);
        Assert.Equal(Currency.USD, netflix.Currency);
        Assert.Equal(605.00m, netflix.AmountInBase);
        Assert.Equal(Frequency.Monthly, netflix.Frequency);
        Assert.True(netflix.IsRecurring);
    }

    [Fact]
    public async Task ConfirmingAnOccurrence_TurnsItIntoARealExpense_WithTheRealAmount()
    {
        await SeedEnunciadoAsync();

        var confirmed = await ConfirmAsync(2, "Recibo luz", 1_450m, new DateOnly(2026, 11, 20), paidOn: new DateOnly(2026, 11, 17), category: Services);

        var month = await _service.GetMonthAsync(2026, 11);
        var light = month.Items.Single(i => i.Name == "Recibo luz");
        Assert.Equal(7, month.Items.Count);                    // the expectation was replaced, not added
        Assert.False(light.IsExpected);
        Assert.Equal(LedgerStatus.Spent, light.Status);
        Assert.Equal(1_450m, light.Amount);                    // what the bill really said
        Assert.Equal(1_450m, confirmed.AmountInBase);
        Assert.Equal(6_366.60m + 1_450m, month.TotalSpent);
        Assert.Equal(21_905m - 1_300m, month.TotalPending);
    }

    [Fact]
    public async Task AnOccurrence_CannotBeConfirmedTwice_AndMustBeAValidDate()
    {
        await SeedEnunciadoAsync();
        await ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 21)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmAsync(99, "X", 1m, new DateOnly(2026, 11, 20)));
        Assert.Equal(1, _expenses.Items.Count(e => e.RecurringExpenseId == 2));
    }

    [Fact]
    public async Task AnOccurrencePaidInAnotherMonth_CountsInTheMonthItWasPaid()
    {
        await SeedEnunciadoAsync();
        await ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20), paidOn: new DateOnly(2026, 12, 2), category: Services);

        var november = await _service.GetMonthAsync(2026, 11);
        var december = await _service.GetMonthAsync(2026, 12);

        Assert.DoesNotContain(november.Items, i => i.Name == "Recibo luz");              // not expected any more
        Assert.Contains(december.Items, i => i.Name == "Recibo luz" && i.Status == LedgerStatus.Spent && i.Date == new DateOnly(2026, 12, 2));
        Assert.Contains(december.Items, i => i.Name == "Recibo luz" && i.IsExpected);    // and December's own is expected
    }

    [Fact]
    public async Task ASkippedOccurrence_StopsCounting_AndCanBeRestored()
    {
        await SeedEnunciadoAsync();

        await _templates.SkipAsync(1, new DateOnly(2026, 11, 15));
        Assert.DoesNotContain((await _service.GetMonthAsync(2026, 11)).Items, i => i.Name == "Netflix");
        Assert.Equal(21_905m - 605m, (await _service.GetMonthAsync(2026, 11)).TotalPending);
        Assert.Contains((await _service.GetMonthAsync(2026, 12)).Items, i => i.Name == "Netflix");   // only that time

        await _templates.UnskipAsync(1, new DateOnly(2026, 11, 15));
        Assert.Contains((await _service.GetMonthAsync(2026, 11)).Items, i => i.Name == "Netflix");
    }

    [Fact]
    public async Task AnnualInsurance_AppearsOnlyInItsAnniversaryMonth()
    {
        await SeedEnunciadoAsync();

        Assert.Contains((await _service.GetMonthAsync(2026, 11)).Items, i => i.Name == "Seguro");
        Assert.DoesNotContain((await _service.GetMonthAsync(2026, 12)).Items, i => i.Name == "Seguro");
        Assert.DoesNotContain((await _service.GetMonthAsync(2026, 4)).Items, i => i.Name == "Seguro");
        Assert.Contains((await _service.GetMonthAsync(2027, 11)).Items, i => i.Name == "Seguro");
    }

    [Fact]
    public async Task Netflix_IsExpectedEveryMonthFromItsStart_AndNotBefore()
    {
        await SeedEnunciadoAsync();

        for (var m = 1; m <= 12; m++)
            Assert.Contains((await _service.GetMonthAsync(2026, m)).Items, i => i.Name == "Netflix");

        Assert.DoesNotContain((await _service.GetMonthAsync(2025, 12)).Items, i => i.Name == "Netflix");
    }

    [Fact]
    public async Task PastOccurrences_StayToConfirm_UntilTheUserConfirmsThem()
    {
        await SeedEnunciadoAsync();

        var october = await _service.GetMonthAsync(2026, 10);
        var december = await _service.GetMonthAsync(2026, 12);

        Assert.Equal(OccurrenceState.ToConfirm, october.Items.Single(i => i.Name == "Netflix").State);
        Assert.Equal(0m, october.TotalSpent);
        Assert.All(december.Items, i => Assert.Equal(LedgerStatus.Pending, i.Status));
    }

    [Fact]
    public async Task Month_GroupsTotalsByCategory()
    {
        await SeedEnunciadoAsync();

        var month = await _service.GetMonthAsync(2026, 11);

        var food = month.ByCategory.Single(c => c.CategoryId == Food);
        Assert.Equal(5_585.40m, food.Spent);
        Assert.Equal(0m, food.Pending);
        var insurance = month.ByCategory.Single(c => c.CategoryId == Insurance);
        Assert.Equal(20_000m, insurance.Pending);
        Assert.Equal("Seguros", insurance.CategoryName);
    }

    [Fact]
    public async Task ARefund_LowersTheSpending_AndKeepsItsSign()
    {
        await _service.CreateAsync(Spend("Super", 1_000m, new DateOnly(2026, 11, 3)));
        var refund = Spend("Super", 300m, new DateOnly(2026, 11, 5));
        refund.IsRefund = true;
        await _service.CreateAsync(refund);

        var month = await _service.GetMonthAsync(2026, 11);

        Assert.Equal(700m, month.TotalSpent);
        Assert.Equal(-300m, month.Items.Single(i => i.IsRefund).AmountInBase);
    }

    // ---------- Where the money came from ----------

    [Fact]
    public async Task EveryExpense_NeedsAnOrigin()
    {
        var withoutAccount = Spend("Super", 100m, new DateOnly(2026, 11, 3));
        withoutAccount.AccountId = null;
        var unspecified = Spend("Super", 100m, new DateOnly(2026, 11, 3));
        unspecified.PaymentMethod = PaymentMethod.Unspecified;
        var card = Spend("Super", 100m, new DateOnly(2026, 11, 3));
        card.PaymentMethod = PaymentMethod.CreditCard;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(withoutAccount));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(unspecified));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(card));
        Assert.Empty(_expenses.Items);
    }

    [Fact]
    public async Task TheAccount_MustMatchHowItWasPaid_BeActive_AndStartBeforeTheExpense()
    {
        await _accounts.AddAsync(new Account { Name = "Banco X", AccountType = AccountType.Bank, Currency = Currency.DOP, OpeningDate = new DateOnly(2026, 11, 10) });
        await _accounts.AddAsync(new Account { Name = "Cerrada", AccountType = AccountType.Bank, Currency = Currency.DOP, OpeningDate = new DateOnly(2026, 1, 1), IsActive = false });

        var bankAsCash = Spend("Super", 100m, new DateOnly(2026, 11, 12));
        bankAsCash.AccountId = 2;                                   // a bank account, but "Efectivo" was chosen
        var inactive = Spend("Super", 100m, new DateOnly(2026, 11, 12));
        inactive.PaymentMethod = PaymentMethod.BankAccount;
        inactive.AccountId = 3;
        var tooEarly = Spend("Super", 100m, new DateOnly(2026, 11, 3));
        tooEarly.PaymentMethod = PaymentMethod.BankAccount;
        tooEarly.AccountId = 2;
        var fine = Spend("Super", 100m, new DateOnly(2026, 11, 12));
        fine.PaymentMethod = PaymentMethod.BankAccount;
        fine.AccountId = 2;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(bankAsCash));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(inactive));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(tooEarly));
        var created = await _service.CreateAsync(fine);

        Assert.Equal(PaymentMethod.BankAccount, created.PaymentMethod);
        Assert.Equal(2, created.AccountId);
    }

    [Fact]
    public async Task WhenTheAccountHasAnotherCurrency_TheChargedAmountIsKept_OrEstimated()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        await _accounts.AddAsync(new Account { Name = "Efectivo USD", AccountType = AccountType.Cash, Currency = Currency.USD, OpeningDate = new DateOnly(2026, 1, 1) });

        var estimated = Spend("Compra", 6_000m, new DateOnly(2026, 11, 3));
        estimated.AccountId = 2;
        var given = Spend("Compra", 6_000m, new DateOnly(2026, 11, 4));
        given.AccountId = 2;
        given.ChargedAmount = 99.50m;

        Assert.Equal(100m, (await _service.CreateAsync(estimated)).ChargedAmount);
        Assert.Equal(99.50m, (await _service.CreateAsync(given)).ChargedAmount);
        Assert.Null((await _service.CreateAsync(Spend("Mismo", 10m, new DateOnly(2026, 11, 5)))).ChargedAmount);
    }

    [Fact]
    public async Task TheLastOrigin_IsTheOneOfTheMostRecentExpenseWithThatName()
    {
        await _accounts.AddAsync(new Account { Name = "Banco X", AccountType = AccountType.Bank, Currency = Currency.DOP, OpeningDate = new DateOnly(2026, 1, 1) });
        await _service.CreateAsync(Spend("Super", 100m, new DateOnly(2026, 10, 1)));
        var bank = Spend("super", 100m, new DateOnly(2026, 11, 1));
        bank.PaymentMethod = PaymentMethod.BankAccount;
        bank.AccountId = 2;
        await _service.CreateAsync(bank);

        var last = await _service.GetLastOriginAsync("SUPER");

        Assert.Equal((PaymentMethod.BankAccount, (int?)2), last);
        Assert.Null(await _service.GetLastOriginAsync("Nunca"));
    }

    // ---------- Rules of a normal expense ----------

    [Fact]
    public async Task Create_ForeignCurrencyWithoutRate_Throws_AndSavesNothing()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.CreateAsync(Spend("Amazon", 10m, new DateOnly(2026, 11, 1), currency: Currency.USD)));

        Assert.Empty(_expenses.Items);
    }

    [Fact]
    public async Task Create_KeepsTheRateUsed()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60.50m });

        var created = await _service.CreateAsync(Spend("Spotify", 10m, new DateOnly(2026, 11, 4), Subscriptions, Currency.USD));

        Assert.Equal(60.50m, created.ExchangeRateUsed);
        Assert.Equal(605.00m, created.AmountInBase);
    }

    [Fact]
    public async Task Create_WithMissingOrInactiveCategory_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(Spend("X", 10m, new DateOnly(2026, 11, 1), category: 99)));

        _categories.Items.Single(c => c.Id == Food).IsActive = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(Spend("X", 10m, new DateOnly(2026, 11, 1), Food)));
    }

    [Fact]
    public async Task Update_KeepingItsOwnInactiveCategory_IsAllowed()
    {
        var created = await _service.CreateAsync(Spend("Super", 100m, new DateOnly(2026, 11, 1), Food));
        _categories.Items.Single(c => c.Id == Food).IsActive = false;

        var updated = await _service.UpdateAsync(created.Id, Spend("Super 2", 150m, new DateOnly(2026, 11, 1), Food));

        Assert.Equal("Super 2", updated.Name);
        Assert.Equal(150m, updated.AmountInBase);
    }

    [Fact]
    public async Task Update_DoesNotUnlinkAnOccurrence()
    {
        await SeedEnunciadoAsync();
        var confirmed = await ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20));

        var updated = await _service.UpdateAsync(confirmed.Id, Spend("Recibo luz", 1_500m, new DateOnly(2026, 11, 21), Services));

        Assert.Equal(2, updated.RecurringExpenseId);
        Assert.Equal(new DateOnly(2026, 11, 20), updated.OccurrenceDate);
    }

    [Fact]
    public async Task DeletingAConfirmedExpense_MakesItsOccurrenceExpectedAgain()
    {
        await SeedEnunciadoAsync();
        var confirmed = await ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20));

        await _service.DeleteAsync(confirmed.Id);

        var light = (await _service.GetMonthAsync(2026, 11)).Items.Single(i => i.Name == "Recibo luz");
        Assert.True(light.IsExpected);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteAsync(confirmed.Id));
    }

    [Fact]
    public async Task Restore_AfterDelete_BringsBackTheSameExpense_KeepingItsBaseAmount()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60.50m });
        var created = await _service.CreateAsync(Spend("Spotify", 10m, new DateOnly(2026, 11, 4), Subscriptions, Currency.USD));
        var before = await _service.GetByIdAsync(created.Id);
        await _service.DeleteAsync(created.Id);
        Assert.Null(await _service.GetByIdAsync(created.Id));

        // The rate changes while the toast is on screen: the restored amount keeps the value it had.
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 70m });
        var restored = await _service.RestoreAsync(before!);

        var again = await _service.GetByIdAsync(restored.Id);
        Assert.NotNull(again);
        Assert.Equal("Spotify", again.Name);
        Assert.Equal(10m, again.Amount);
        Assert.Equal(Currency.USD, again.Currency);
        Assert.Equal(before!.AmountInBase, again.AmountInBase);
        Assert.Equal(before.ExchangeRateUsed, again.ExchangeRateUsed);
        Assert.Equal(new DateOnly(2026, 11, 4), again.Date);
        Assert.Equal(Subscriptions, again.CategoryId);
        Assert.Equal(FakeAccounts.CashId, again.AccountId);
        Assert.Single((await _service.GetMonthAsync(2026, 11)).Items, i => i.Name == "Spotify");
    }

    [Fact]
    public async Task Restore_OfAConfirmedOccurrence_LinksItAgain_WhileTheTemplateExists()
    {
        await SeedEnunciadoAsync();
        var confirmed = await ConfirmAsync(2, "Recibo luz", 1_300m, new DateOnly(2026, 11, 20));
        var before = await _service.GetByIdAsync(confirmed.Id);
        await _service.DeleteAsync(confirmed.Id);

        var restored = await _service.RestoreAsync(before!);

        Assert.Equal(2, restored.RecurringExpenseId);
        Assert.Equal(new DateOnly(2026, 11, 20), restored.OccurrenceDate);
        Assert.False((await _service.GetMonthAsync(2026, 11)).Items.Single(i => i.Name == "Recibo luz").IsExpected);
    }

    [Fact]
    public async Task Restore_WithAnInactiveCategory_StillWorks_ButNotWithAMissingOne()
    {
        var created = await _service.CreateAsync(Spend("Cine", 300m, new DateOnly(2026, 11, 6), Leisure));
        var before = await _service.GetByIdAsync(created.Id);
        await _service.DeleteAsync(created.Id);

        _categories.Items.Single(c => c.Id == Leisure).IsActive = false;
        await _service.RestoreAsync(before!);   // it already had that category

        before!.CategoryId = 999;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.RestoreAsync(before));
    }

    [Fact]
    public async Task YearTotals_GivesTwelveMonths_WithSpentAndPendingInBaseCurrency()
    {
        await SeedEnunciadoAsync();

        var totals = await _service.GetYearTotalsAsync(2026);

        Assert.Equal(12, totals.Length);
        var november = await _service.GetMonthAsync(2026, 11);
        Assert.Equal(november.TotalSpent + november.TotalPending, totals[10]);
        // January only has the two monthly templates (Netflix 605 + luz 1,300).
        Assert.Equal(1_905m, totals[0]);
        Assert.All(await _service.GetYearTotalsAsync(2020), t => Assert.Equal(0m, t));
    }

    [Fact]
    public async Task YearTotals_WithAnInvalidYear_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GetYearTotalsAsync(0));
    }

    [Fact]
    public async Task LastCategory_IsTheOneOfTheMostRecentExpenseWithThatName_IgnoringCase()
    {
        await _service.CreateAsync(Spend("Supermercado", 500m, new DateOnly(2026, 10, 1), Food));
        await _service.CreateAsync(Spend("supermercado", 700m, new DateOnly(2026, 11, 3), Leisure));

        Assert.Equal(Leisure, await _service.GetLastCategoryIdAsync("SUPERMERCADO"));
        Assert.Null(await _service.GetLastCategoryIdAsync("Nunca usado"));
        Assert.Null(await _service.GetLastCategoryIdAsync("  "));
    }

    [Fact]
    public async Task Search_FindsByPartOfTheName_IgnoringCase_NewestFirst_AndCapped()
    {
        await _service.CreateAsync(Spend("Supermercado Nacional", 500m, new DateOnly(2026, 9, 3)));
        await _service.CreateAsync(Spend("Mi SUPERMERCADO", 700m, new DateOnly(2026, 11, 10)));
        await _service.CreateAsync(Spend("Supermercado Bravo", 900m, new DateOnly(2026, 10, 1)));
        await _service.CreateAsync(Spend("Cine", 300m, new DateOnly(2026, 11, 12), Leisure));

        var found = await _service.SearchAsync("super");

        // The names that start with the text come first, then the newest.
        Assert.Equal(new[] { "Supermercado Bravo", "Supermercado Nacional", "Mi SUPERMERCADO" }, found.Select(r => r.Name));
        Assert.Equal("Comida", found[0].CategoryName);
        Assert.Equal(new DateOnly(2026, 10, 1), found[0].MonthToShow);

        Assert.Equal(2, (await _service.SearchAsync("super", max: 2)).Count);
        Assert.Empty(await _service.SearchAsync("   "));
        Assert.Empty(await _service.SearchAsync("nada parecido"));
    }

    [Fact]
    public async Task Search_OnlyLooksAtTheLast12Months_ButAlwaysFindsActiveRecurringExpenses()
    {
        await _service.CreateAsync(Spend("Gym viejo", 400m, new DateOnly(2025, 6, 1)));
        await AddTemplateAsync("Gym mensual", 600m, new DateOnly(2024, 1, 5), Frequency.Monthly, Leisure);
        await AddTemplateAsync("Gym terminado", 600m, new DateOnly(2024, 1, 5), Frequency.Monthly, Leisure, end: new DateOnly(2025, 1, 1));

        var found = await _service.SearchAsync("gym");

        var only = Assert.Single(found);
        Assert.Equal("Gym mensual", only.Name);
        Assert.True(only.IsRecurring);
        Assert.Equal(new DateOnly(2026, 11, 18), only.MonthToShow);   // a recurring expense opens in the current month
    }
}
