using Bunit;
using ExpenseTracker.Core.Application.DTOs.Accounts;
using ExpenseTracker.Core.Application.DTOs.Certificates;
using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Application.Services;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Core.Domain.Helpers;
using ExpenseTracker.Tests.Fakes;
using ExpenseTracker.Web.Components.Pages.Accounts;
using ExpenseTracker.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseTracker.Tests.Components;

/// <summary>The certificate form and detail render and react: a wrong field binding only fails at run time.</summary>
public class CertificateScreensTests : UiTestContext
{
    private readonly CertificateService _certificates;

    private static readonly List<AccountDto> Accounts = new()
    {
        new() { Id = 1, Name = "Banco X", AccountType = AccountType.Bank, Currency = Currency.DOP, IsActive = true }
    };

    public CertificateScreensTests()
    {
        var dates = new FixedDateProvider(new DateOnly(2026, 12, 4));
        var settings = new FakeRepository<UserSettings>();
        settings.Items.Add(new UserSettings { Id = 1, BaseCurrency = Currency.DOP });
        var currency = new CurrencyService(settings, new FakeRepository<ExchangeRate>(), dates);
        var accounts = new FakeRepository<Account>();
        var transfers = new FakeRepository<Transfer>();
        var adjustments = new FakeRepository<AccountAdjustment>();
        var incomes = new FakeRepository<Income>();
        var expenses = new FakeRepository<Expense>();
        var cardPayments = new FakeRepository<CreditCardPayment>();
        var cardBalances = new FakeRepository<CreditCardBalance>();
        var certificates = new FakeRepository<Certificate>();
        var rates = new FakeRepository<CertificateRate>();
        var debts = new FakeDebtRepository();
        var reference = new Reference();
        var balances = new AccountBalanceService(accounts, transfers, adjustments, incomes, expenses, cardPayments, debts, dates);
        var creditCards = new FakeRepository<CreditCard>();
        var cards = new CreditCardService(creditCards, cardBalances, cardPayments, expenses, accounts, new FakeRepository<Category>(), currency, dates);
        var interest = new CertificateInterestService(certificates, rates, new FakeRepository<CertificateInterestPayment>(), accounts, incomes, reference, currency, dates);
        _certificates = new CertificateService(interest, certificates, rates, accounts, transfers, expenses, balances, cards, reference, currency, dates);

        Services.AddSingleton<IDateProvider>(dates);
        Services.AddSingleton(_certificates);
        Services.AddSingleton(interest);
        Services.AddSingleton(new AccountService(accounts, transfers, adjustments, incomes, expenses, cardPayments, cardBalances, creditCards, debts, currency, dates));
        // Only used when something is saved in a closed month.
        Services.AddSingleton(new ClosedMonthGuard(null!));
    }

    private sealed class Reference : ICertificateReferenceProvider
    {
        public Task<CertificateTables> LoadAsync() => Task.FromResult(new CertificateTables(
            new[] { new InterestWithholdingRate { Rate = 0.10m, EffectiveFrom = new DateOnly(2012, 11, 9) } }, new List<BankHoliday>()));
    }

    [Fact]
    public void TheForm_Opens_AndPreviewsWhileItIsFilled()
    {
        var cut = Render<CertificateForm>(p => p.Add(f => f.Visible, true).Add(f => f.Accounts, Accounts));

        void Fill(string label, string value)
        {
            var id = cut.FindAll("label").First(l => l.TextContent.Trim() == label).GetAttribute("for");
            cut.Find($"#{id}").Change(value);
        }

        Fill("Fecha de apertura", "2026-11-20");
        Fill("Monto inicial", "50000");
        Fill("Tasa de interés anual (%)", "7.90");

        cut.WaitForAssertion(() => Assert.Contains("7.11", cut.Find("[data-testid=certificate-tae]").TextContent));
        Assert.Contains("3,746.94", cut.Markup);
    }

    [Theory]
    [InlineData("Cambiar tasa", "Tasa nueva (%)")]
    [InlineData("Editar", "Fecha de vencimiento")]
    [InlineData("Cambiar forma de pago", "Desde el próximo pago")]
    [InlineData("Cancelar antes", "Penalidad")]
    public async Task TheDetail_OpensEachDialog(string action, string field)
    {
        var accountId = await _certificates.CreateAsync(new CertificateInput
        {
            Name = "Certificado Banco X", InitialAmount = 50_000m, OpeningDate = new DateOnly(2026, 11, 20), AnnualRate = 7.90m
        });
        var cut = Render<CertificateDetail>(p => p.Add(d => d.AccountId, accountId));
        cut.WaitForAssertion(() => Assert.Contains("153.61", cut.Markup));

        var button = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == action);
        if (button is null)
        {
            cut.Find("[aria-label='Acciones del certificado']").Click();
            button = cut.FindAll("button").First(b => b.TextContent.Trim() == action);
        }

        button.Click();

        Assert.Contains(cut.FindAll("label"), l => l.TextContent.Trim() == field);
    }
}
