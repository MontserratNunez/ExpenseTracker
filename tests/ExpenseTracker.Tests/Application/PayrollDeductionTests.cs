using ExpenseTracker.Core.Application.DTOs.Incomes;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;
using ExpenseTracker.Infrastructure.Persistence.Context;
using ExpenseTracker.Tests.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ExpenseTracker.Tests.Application;

/// <summary>Phase 15C: payroll deductions, with the values the database is seeded with.</summary>
public class PayrollDeductionTests
{
    private static readonly PayrollTables Tables = SeededTables();

    private readonly FakeIncomeSourceRepository _sources = new();
    private readonly FakeRepository<Income> _incomes = new();
    private readonly FakeRepository<Account> _accounts = FakeAccounts.WithCash();
    private readonly FixedDateProvider _dates = new(new DateOnly(2026, 11, 10));
    private readonly IncomeService _income;

    public PayrollDeductionTests()
    {
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), _dates);
        _income = new IncomeService(_sources, _incomes, new FakeBudgetPlanRepository(), _accounts,
            new FakeRepository<SkippedOccurrence>(), currency, _dates, new Provider());
    }

    private sealed class Provider : IPayrollReferenceProvider
    {
        public Task<PayrollTables> LoadAsync() => Task.FromResult(Tables);
    }

    private sealed class NoUser : ICurrentUserService
    {
        public string UserId => string.Empty;
    }

    private static PayrollTables SeededTables()
    {
        // Only the model is read: nothing connects to a server.
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=none;Database=none").Options;
        using var context = new AppDbContext(options, new NoUser());
        var model = context.GetService<IDesignTimeModel>().Model;

        List<T> Seed<T>() where T : new()
            => model.FindEntityType(typeof(T))!.GetSeedData().Select(row =>
            {
                var item = new T();
                foreach (var (name, value) in row)
                    typeof(T).GetProperty(name)!.SetValue(item, value);
                return item;
            }).ToList();

        return new PayrollTables(Seed<PayrollDeductionRate>(), Seed<IncomeTaxBracket>());
    }

    private static PayrollDeductionResult Salaried(decimal gross, int year, int month, decimal other = 0m)
        => PayrollDeductionCalculator.Calculate(gross, true, true, other, Tables, new DateOnly(year, month, 1));

    [Theory]
    [InlineData(30000, 912.00, 861.00, 0.00, 28227.00)]
    [InlineData(50000, 1520.00, 1435.00, 1854.00, 45191.00)]
    [InlineData(300000, 7059.79, 8610.00, 59665.49, 224664.72)]
    public void Salaried_In2026(double gross, double sfs, double afp, double isr, double net)
    {
        var result = Salaried((decimal)gross, 2026, 11);

        Assert.Equal((decimal)sfs, result.Sfs);
        Assert.Equal((decimal)afp, result.Afp);
        Assert.Equal((decimal)isr, result.Isr);
        Assert.Equal((decimal)net, result.NetMonthly);
    }

    [Theory]
    [InlineData(30000, 0.00, 28227.00)]
    [InlineData(50000, 1056.75, 45988.25)]
    [InlineData(300000, 58436.72, 225893.49)]
    public void Salaried_In2027_UsesTheNewScale(double gross, double isr, double net)
    {
        var result = Salaried((decimal)gross, 2027, 1);

        Assert.Equal((decimal)isr, result.Isr);
        Assert.Equal((decimal)net, result.NetMonthly);
    }

    [Fact]
    public void OptionsAndOtherDeductions()
    {
        var month = new DateOnly(2026, 11, 1);

        Assert.Equal(50000m, PayrollDeductionCalculator.Calculate(50000m, false, false, 0m, Tables, month).NetMonthly);
        Assert.Equal(47045m, PayrollDeductionCalculator.Calculate(50000m, true, false, 0m, Tables, month).NetMonthly);
        Assert.Equal(44191m, Salaried(50000m, 2026, 11, 1000m).NetMonthly);
    }

    [Fact]
    public void AMonthBeforeTheRates_UsesTheOldest_AndWarns()
    {
        Assert.NotNull(Salaried(50000m, 2026, 1).Warning);
        Assert.Null(Salaried(50000m, 2026, 2).Warning);
    }

    private async Task<int> SalaryAsync(decimal amount, Frequency frequency = Frequency.Monthly, DateOnly? start = null, bool withheld = true)
        => (await _income.CreateSourceAsync(new IncomeSourceInput
        {
            Name = "Sueldo", Amount = amount, Frequency = frequency, StartDate = start ?? new DateOnly(2026, 11, 1),
            AppliesSocialSecurity = withheld, AppliesIncomeTax = withheld
        })).Id;

    [Fact]
    public async Task TheIncomeOfTheApp_IsTheNet_OfEachMonth()
    {
        var id = await SalaryAsync(50000m);

        Assert.Equal(45191m, (await _income.GetMonthlyIncomeAsync(2026, 11)).Total);
        Assert.Equal(45988.25m, await _income.GetMonthlyBaseAsync(id, 2027, 1));
        Assert.Equal(45191m, Assert.Single(await _income.ListSourcesAsync()).NetAmount);
    }

    [Fact]
    public async Task AQuincenalSalary_IsTheMonthlyGross_PaidInTwoHalves()
    {
        await SalaryAsync(30000m, Frequency.Biweekly, new DateOnly(2026, 5, 1));

        var payroll = Assert.Single(await _income.GetPayrollBreakdownAsync(2026, 5)).Payroll;
        var payments = await _income.GetOccurrencesAsync(2026, 5);

        Assert.Equal(30000m, payroll.GrossMonthly);
        Assert.Equal(2, payments.Count);
        Assert.All(payments, p => Assert.Equal(15000m, p.Deductions!.Gross));
        Assert.Equal(payroll.NetMonthly, (await _income.GetMonthlyIncomeAsync(2026, 5)).Total);
    }

    [Fact]
    public async Task ChangingTheDeductionsFromNextMonth_KeepsThisOne()
    {
        var id = await SalaryAsync(50000m, withheld: false);

        await _income.UpdateSourceAsync(id, new IncomeSourceInput
        {
            Name = "Sueldo", Amount = 50000m, StartDate = new DateOnly(2026, 11, 1),
            AppliesSocialSecurity = true, AppliesIncomeTax = true, ChangeFrom = new DateOnly(2026, 12, 1)
        });

        Assert.Equal(50000m, (await _income.GetMonthlyIncomeAsync(2026, 11)).Total);
        Assert.Equal(45191m, (await _income.GetMonthlyIncomeAsync(2026, 12)).Total);
    }

    [Fact]
    public async Task Confirming_KeepsThePictureOfTheCalculation()
    {
        var id = await SalaryAsync(50000m);
        var date = new DateOnly(2026, 11, 1);

        await _income.CreateAsync(new IncomeInput
        {
            Description = "Sueldo", Amount = 45191m, AccountId = FakeAccounts.CashId, Date = date,
            IncomeSourceId = id, OccurrenceDate = date
        });

        var income = Assert.Single(_incomes.Items);
        Assert.Equal(IncomeDeductionMode.Calculated, income.DeductionMode);
        Assert.Equal((50000m, 1520m, 1435m, 1854m), (income.GrossAmount, income.SfsAmount, income.AfpAmount, income.IsrAmount));
        var month = (await _income.GetDeductionsByMonthAsync(2026))[10];
        Assert.Equal((50000m, 4809m), (month.Gross, month.Total));
    }

    [Fact]
    public async Task AdjustingToThePaySlip_MustAddUp()
    {
        var input = new IncomeInput
        {
            Description = "Sueldo", Amount = 45000m, AccountId = FakeAccounts.CashId, Date = new DateOnly(2026, 11, 1),
            Deductions = new IncomeDeductionsInput { Gross = 50000m, Sfs = 1520m, Afp = 1435m, Isr = 1854m }
        };

        await Assert.ThrowsAsync<ArgumentException>(() => _income.CreateAsync(input));
        input.Deductions.Other = 191m;
        await _income.CreateAsync(input);

        Assert.Equal(IncomeDeductionMode.CalculatedEdited, Assert.Single(_incomes.Items).DeductionMode);
    }
}
