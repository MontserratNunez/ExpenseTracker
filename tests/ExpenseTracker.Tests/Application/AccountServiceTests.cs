using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.Settings;
using ExpenseTracker.Core.Application.Helpers;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Tests.Fakes;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 17: accounts, transfers and adjustments. The balance is always calculated, never written.</summary>
public class AccountServiceTests
{
    private static readonly DateOnly Today = new(2026, 12, 2);
    private static readonly DateOnly Opening = new(2026, 11, 1);

    private readonly FakeRepository<Account> _accounts = new();
    private readonly FakeRepository<Transfer> _transfers = new();
    private readonly FakeRepository<AccountAdjustment> _adjustments = new();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Expense> _expenses = new();
    private readonly FakeRepository<ExchangeRate> _rates = new();
    private readonly FixedDateProvider _dates = new(Today);
    private readonly CurrencyService _currency;
    private readonly AccountService _service;
    private readonly AccountMovementService _movements;

    public AccountServiceTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        _currency = new CurrencyService(settings, _rates, _dates);
        var balances = new AccountBalanceService(_accounts, _transfers, _adjustments, _incomes, _expenses, new FakeRepository<CreditCardPayment>(), new FakeDebtRepository(), _dates);
        _service = new AccountService(_accounts, _transfers, _adjustments, _incomes, _expenses, new FakeRepository<CreditCardPayment>(), new FakeRepository<CreditCardBalance>(), new FakeRepository<CreditCard>(), new FakeDebtRepository(), _currency, _dates);
        _movements = new AccountMovementService(_accounts, _transfers, _adjustments, balances, _dates);
    }

    private async Task<int> AddAsync(string name, decimal opening = 0m, AccountType type = AccountType.Bank,
        AccountPurpose purpose = AccountPurpose.Operating, Currency currency = Currency.DOP)
        => (await _service.CreateAsync(new AccountInput
        {
            Name = name, AccountType = type, Purpose = purpose, Currency = currency, OpeningBalance = opening, OpeningDate = Opening
        })).Id;

    private async Task<decimal> BalanceAsync(int id) => (await _service.GetByIdAsync(id))!.Balance;

    // ---------- Balances ----------

    [Fact]
    public async Task Balance_IsTheOpeningBalancePlusItsMovements()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var wallet = await AddAsync("Billetera", 500m, AccountType.Cash);
        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = wallet, AmountFrom = 2_000m, Date = new DateOnly(2026, 11, 20) });
        await _movements.AdjustAsync(new AdjustmentInput { AccountId = bank, Amount = -150m, Date = new DateOnly(2026, 11, 25), Reason = "Comisión" });

        Assert.Equal(7_850m, await BalanceAsync(bank));
        Assert.Equal(2_500m, await BalanceAsync(wallet));
    }

    [Fact]
    public async Task BalanceOnADate_IgnoresWhatHappenedAfterIt()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var wallet = await AddAsync("Billetera", 0m, AccountType.Cash);
        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = wallet, AmountFrom = 2_000m, Date = new DateOnly(2026, 11, 20) });
        var balances = new AccountBalanceService(_accounts, _transfers, _adjustments, _incomes, _expenses, new FakeRepository<CreditCardPayment>(), new FakeDebtRepository(), _dates);

        Assert.Equal(10_000m, await balances.GetBalanceAsync(bank, new DateOnly(2026, 11, 19)));
        Assert.Equal(8_000m, await balances.GetBalanceAsync(bank, new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public async Task ATransfer_DoesNotChangeTheTotalOfTheAccounts()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var savings = await AddAsync("Ahorro", 1_000m, purpose: AccountPurpose.Savings);

        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = savings, AmountFrom = 3_000m, Date = Today });

        Assert.Equal(11_000m, await BalanceAsync(bank) + await BalanceAsync(savings));
        var summary = await _service.GetSummaryAsync();
        Assert.Equal(7_000m, summary.Operating);
        Assert.Equal(4_000m, summary.Savings);
        Assert.Equal(11_000m, summary.Total);
    }

    // ---------- Currencies ----------

    [Fact]
    public async Task ATransferBetweenCurrencies_KeepsBothAmounts_AndShowsTheRate()
    {
        var pesos = await AddAsync("Banco X", 20_000m);
        var dollars = await AddAsync("Banco X USD", 0m, currency: Currency.USD);

        await _movements.TransferAsync(new TransferInput
        {
            FromAccountId = pesos, ToAccountId = dollars, AmountFrom = 6_100m, AmountTo = 100m, Date = Today
        });

        Assert.Equal(13_900m, await BalanceAsync(pesos));
        Assert.Equal(100m, await BalanceAsync(dollars));
        Assert.Equal("1 USD = 61.00 DOP", ExchangeRateText.Implied(Currency.DOP, 6_100m, Currency.USD, 100m, Currency.DOP));
        Assert.Equal("1 USD = 61.00 DOP", ExchangeRateText.Implied(Currency.USD, 100m, Currency.DOP, 6_100m, Currency.DOP));

        var line = (await _service.GetStatementAsync(dollars)).Lines.First();
        Assert.Equal(6_100m, line.OtherAmount);
        Assert.Equal(Currency.DOP, line.OtherCurrency);
    }

    [Fact]
    public async Task ATransferBetweenCurrencies_NeedsTheAmountThatArrived()
    {
        var pesos = await AddAsync("Banco X", 20_000m);
        var dollars = await AddAsync("Banco X USD", 0m, currency: Currency.USD);

        await Assert.ThrowsAsync<ArgumentException>(() => _movements.TransferAsync(
            new TransferInput { FromAccountId = pesos, ToAccountId = dollars, AmountFrom = 6_100m, Date = Today }));
    }

    [Fact]
    public async Task SameCurrency_IgnoresTheSecondAmount()
    {
        var a = await AddAsync("A", 1_000m);
        var b = await AddAsync("B");

        await _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = b, AmountFrom = 400m, AmountTo = 999m, Date = Today });

        Assert.Equal(400m, await BalanceAsync(b));
    }

    [Fact]
    public async Task Summary_ConvertsForeignAccountsWithTheRateOfToday()
    {
        await _currency.SetRateAsync(new ExchangeRateInput { Currency = Currency.USD, RateToBase = 60m });
        await AddAsync("Banco X", 1_000m);
        await AddAsync("Banco X USD", 100m, currency: Currency.USD, purpose: AccountPurpose.Savings);

        var summary = await _service.GetSummaryAsync();

        Assert.Equal(1_000m, summary.Operating);
        Assert.Equal(6_000m, summary.Savings);
        Assert.Equal(6_000m, (await _service.GetByIdAsync(2))!.BalanceInBase);
    }

    // ---------- Adjusting the balance ----------

    [Fact]
    public async Task AdjustToBalance_CreatesTheExactDifference()
    {
        var bank = await AddAsync("Banco X", 10_000m);

        var up = await _movements.AdjustToBalanceAsync(bank, 12_430m, Today, "Conciliación");
        Assert.Equal(2_430m, up);
        Assert.Equal(12_430m, await BalanceAsync(bank));

        var down = await _movements.AdjustToBalanceAsync(bank, 12_000m, Today, "Conciliación");
        Assert.Equal(-430m, down);
        Assert.Equal(12_000m, await BalanceAsync(bank));
        Assert.Equal(2, _adjustments.Items.Count);
    }

    [Fact]
    public async Task AdjustToBalance_WhenItAlreadyMatches_Throws()
    {
        var bank = await AddAsync("Banco X", 10_000m);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _movements.AdjustToBalanceAsync(bank, 10_000m, Today, "x"));
        Assert.Empty(_adjustments.Items);
    }

    [Fact]
    public async Task Adjustment_NeedsAMotive_AndAnAmount()
    {
        var bank = await AddAsync("Banco X", 10_000m);

        await Assert.ThrowsAsync<ArgumentException>(() => _movements.AdjustAsync(new AdjustmentInput { AccountId = bank, Amount = 5m, Date = Today, Reason = " " }));
        await Assert.ThrowsAsync<ArgumentException>(() => _movements.AdjustAsync(new AdjustmentInput { AccountId = bank, Amount = 0m, Date = Today, Reason = "x" }));
    }

    // ---------- Statement ----------

    [Fact]
    public async Task Statement_ListsNewestFirst_WithTheBalanceAfterEachLine()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var wallet = await AddAsync("Billetera", 0m, AccountType.Cash);
        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = wallet, AmountFrom = 2_000m, Date = new DateOnly(2026, 11, 20), Description = "Cajero" });
        await _movements.AdjustAsync(new AdjustmentInput { AccountId = bank, Amount = 430m, Date = new DateOnly(2026, 11, 28), Reason = "Intereses" });

        var statement = await _service.GetStatementAsync(bank);

        Assert.Equal(new[] { StatementKind.Adjustment, StatementKind.TransferOut, StatementKind.Opening }, statement.Lines.Select(l => l.Kind));
        Assert.Equal(new[] { 8_430m, 8_000m, 10_000m }, statement.Lines.Select(l => l.BalanceAfter));
        Assert.Equal("Transferencia a Billetera: Cajero", statement.Lines[1].Description);
        Assert.Equal(statement.Account.Balance, statement.Lines[0].BalanceAfter);
    }

    [Fact]
    public async Task Statement_Filter_KeepsTheRunningBalance()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var wallet = await AddAsync("Billetera", 0m, AccountType.Cash);
        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = wallet, AmountFrom = 2_000m, Date = new DateOnly(2026, 11, 20) });
        await _movements.AdjustAsync(new AdjustmentInput { AccountId = bank, Amount = 430m, Date = new DateOnly(2026, 11, 28), Reason = "Intereses" });

        var onlyAdjustments = await _service.GetStatementAsync(bank, StatementFilter.Adjustments);

        var line = Assert.Single(onlyAdjustments.Lines);
        Assert.Equal(8_430m, line.BalanceAfter);
    }

    [Fact]
    public async Task DeletingAMovement_RecalculatesTheBalance()
    {
        var bank = await AddAsync("Banco X", 10_000m);
        var wallet = await AddAsync("Billetera", 0m, AccountType.Cash);
        var transfer = await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = wallet, AmountFrom = 2_000m, Date = Today });

        await _movements.DeleteTransferAsync(transfer);

        Assert.Equal(10_000m, await BalanceAsync(bank));
        Assert.Equal(0m, await BalanceAsync(wallet));
    }

    // ---------- Rules ----------

    [Fact]
    public async Task Transfer_Validations()
    {
        var a = await AddAsync("A", 1_000m);
        var b = await AddAsync("B");

        await Assert.ThrowsAsync<ArgumentException>(() => _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = a, AmountFrom = 1m, Date = Today }));
        await Assert.ThrowsAsync<ArgumentException>(() => _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = b, AmountFrom = 0m, Date = Today }));
        await Assert.ThrowsAsync<ArgumentException>(() => _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = b, AmountFrom = 1m, Date = Today.AddDays(1) }));
        await Assert.ThrowsAsync<ArgumentException>(() => _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = b, AmountFrom = 1m, Date = Opening.AddDays(-1) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = 99, AmountFrom = 1m, Date = Today }));
        Assert.Empty(_transfers.Items);
    }

    [Fact]
    public async Task Account_NamesAreUnique_AndOnlyAliasesAreKept()
    {
        await AddAsync("Banco X");

        await Assert.ThrowsAsync<InvalidOperationException>(() => AddAsync("banco x"));
        await Assert.ThrowsAsync<ArgumentException>(() => AddAsync(" "));
        Assert.DoesNotContain(typeof(Account).GetProperties(), p => p.Name.Contains("Number", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Update_OnlyChangesNamePurposeAndActive_NotTheBalance()
    {
        var bank = await AddAsync("Banco X", 5_000m);

        var updated = await _service.UpdateAsync(bank, new AccountInput
        {
            Name = "Banco X ahorro", Purpose = AccountPurpose.Savings, OpeningBalance = 99m, Currency = Currency.USD, IsActive = true
        });

        Assert.Equal("Banco X ahorro", updated.Name);
        Assert.Equal(AccountPurpose.Savings, updated.Purpose);
        Assert.Equal(5_000m, updated.Balance);
        Assert.Equal(Currency.DOP, updated.Currency);
    }

    [Fact]
    public async Task Deactivate_NeedsAZeroBalance_AndAnInactiveAccountTakesNoMovements()
    {
        var bank = await AddAsync("Banco X", 5_000m);
        var other = await AddAsync("Otra");
        var input = new AccountInput { Name = "Banco X", IsActive = false };

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateAsync(bank, input));

        await _movements.TransferAsync(new TransferInput { FromAccountId = bank, ToAccountId = other, AmountFrom = 5_000m, Date = Today });
        await _service.UpdateAsync(bank, input);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _movements.TransferAsync(new TransferInput { FromAccountId = other, ToAccountId = bank, AmountFrom = 1m, Date = Today }));
        Assert.Equal(5_000m, (await _service.GetSummaryAsync()).Total); // the inactive one is not summed
    }

    [Fact]
    public async Task Delete_OnlyWithoutMovements()
    {
        var a = await AddAsync("A", 100m);
        var b = await AddAsync("B");
        var c = await AddAsync("C");
        await _movements.TransferAsync(new TransferInput { FromAccountId = a, ToAccountId = b, AmountFrom = 10m, Date = Today });

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteAsync(a));
        await _service.DeleteAsync(c);

        Assert.Equal(2, _accounts.Items.Count);
    }

    [Fact]
    public void NewCashAccount_IsAnEmptyWalletForTheDayToDay()
    {
        var wallet = AccountService.NewCashAccount(Currency.DOP, Today);

        Assert.Equal("Efectivo", wallet.Name);
        Assert.Equal(AccountType.Cash, wallet.AccountType);
        Assert.Equal(AccountPurpose.Operating, wallet.Purpose);
        Assert.Equal(0m, wallet.OpeningBalance);
    }
}
