using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Accounts and savings (phase 17): money moves between accounts without becoming an expense.</summary>
[Collection(E2ECollection.Name)]
public class AccountsTests
{
    private readonly AppFixture _app;

    public AccountsTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Button(ILocator scope, string name)
        => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Field(ILocator scope, string label)
        => scope.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static async Task CreateAccountAsync(Tab tab, string name, string opening, string? type = null, string? purpose = null, string? currency = null)
    {
        var page = tab.Page;
        await tab.GotoAsync("/cuentas");
        var form = Dialog(page, "Nueva cuenta");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Nueva cuenta" }).First, form);
        await Field(form, "Nombre").FillAsync(name);
        if (type is not null)
            await Field(form, "Tipo").SelectOptionAsync(type);
        if (purpose is not null)
            await Field(form, "Para qué es").SelectOptionAsync(purpose);
        if (currency is not null)
            await Field(form, "Moneda").SelectOptionAsync(currency);
        await Field(form, "Saldo inicial").FillAsync(opening);
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();
    }

    private static async Task OpenAccountAsync(Tab tab, string name)
    {
        var page = tab.Page;
        await tab.GotoAsync("/cuentas");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = name, Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = name, Level = 1 })).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task ACashWithdrawal_MovesMoneyBetweenAccounts_AndNeverBecomesAnExpense()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        // Everyone starts with a wallet.
        await tab.GotoAsync("/cuentas");
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Efectivo", Level = 2 })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Efectivo", Exact = true })).ToBeVisibleAsync();

        await CreateAccountAsync(tab, "Banco X", "10000");
        await CreateAccountAsync(tab, "Ahorro Banco X", "1000", purpose: "Savings");

        await tab.GotoAsync("/cuentas");
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Cuentas de banco", Level = 2 })).ToBeVisibleAsync();
        var cards = page.Locator(".account-summary .stat-card");
        await Expect(cards).ToHaveCountAsync(3);
        await Expect(cards.Nth(0)).ToContainTextAsync("RD$ 10,000.00");   // day to day: the bank plus the empty wallet
        await Expect(cards.Nth(1)).ToContainTextAsync("RD$ 1,000.00");    // savings
        await Expect(cards.Nth(2)).ToContainTextAsync("RD$ 11,000.00");
        await tab.ShotAsync("cuentas-lista", fullPage: true);

        // Withdraw 2,000 at the ATM: a transfer to the wallet.
        await OpenAccountAsync(tab, "Banco X");
        var withdraw = Dialog(page, "Retirar");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Retirar" }).First, withdraw);
        await Expect(withdraw.GetByLabel("A otra cuenta o a efectivo (cajero)")).ToBeCheckedAsync();
        await Field(withdraw, "Hacia la cuenta").SelectOptionAsync(new SelectOptionValue { Label = "Efectivo (DOP)" });
        await Field(withdraw, "Monto (DOP)").FillAsync("2000");
        await Field(withdraw, "Nota (opcional)").FillAsync("Cajero");
        await tab.ShotAsync("cuentas-retirar", withdraw);
        await Button(withdraw, "Guardar").ClickAsync();
        await Expect(withdraw).ToBeHiddenAsync();

        var balance = page.Locator(".account-summary .stat-card");
        await Expect(balance).ToContainTextAsync("RD$ 8,000.00");
        var rows = page.Locator(".statement__row");
        await Expect(rows).ToHaveCountAsync(2);
        await Expect(rows.First).ToContainTextAsync("Transferencia a Efectivo: Cajero");
        await Expect(rows.First).ToContainTextAsync("−RD$ 2,000.00");
        await Expect(rows.First).ToContainTextAsync("RD$ 8,000.00");

        // It is not an expense: Gastos shows nothing for the month.
        await tab.GotoAsync("/gastos");
        await Expect(page.GetByText("Cajero")).ToHaveCountAsync(0);
        await Expect(page.Locator(".empty-state")).ToContainTextAsync("No hay gastos en");

        // Adjust the balance to what the bank says: the app creates the exact difference.
        await OpenAccountAsync(tab, "Banco X");
        var adjust = Dialog(page, "Ajustar saldo");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Ajustar saldo" }).First, adjust);
        await Field(adjust, "Saldo real (DOP)").FillAsync("12430");
        await Expect(adjust).ToContainTextAsync("Se registrará un ajuste de +RD$ 4,430.00");
        await tab.ShotAsync("cuentas-ajustar-saldo", adjust);
        await Button(adjust, "Guardar ajuste").ClickAsync();
        await Expect(adjust).ToBeHiddenAsync();
        await Expect(balance).ToContainTextAsync("RD$ 12,430.00");

        // The filter keeps the running balance, and a movement can be removed.
        await page.Locator(".statement__filter select").SelectOptionAsync("Adjustments");
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(rows.First).ToContainTextAsync("Ajuste: Conciliación con estado de cuenta");
        await Expect(rows.First).ToContainTextAsync("+RD$ 4,430.00");
        await page.Locator(".statement__filter select").SelectOptionAsync("All");
        await Expect(rows).ToHaveCountAsync(3);

        var menu = page.GetByRole(AriaRole.Menu);
        await Tab.ClickUntilAsync(rows.First.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("^Acciones del movimiento") }), menu);
        await menu.GetByRole(AriaRole.Menuitem, new LocatorGetByRoleOptions { Name = "Eliminar" }).ClickAsync();
        await Button(Dialog(page, "Eliminar movimiento"), "Eliminar").ClickAsync();
        await Expect(balance).ToContainTextAsync("RD$ 8,000.00");

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task ATransferBetweenCurrencies_AsksForBothAmounts_AndShowsTheRate()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        await CreateAccountAsync(tab, "Banco X", "20000");
        await CreateAccountAsync(tab, "Banco X USD", "0", currency: "USD");

        await OpenAccountAsync(tab, "Banco X USD");
        var deposit = Dialog(page, "Depositar");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Depositar" }).First, deposit);
        await Field(deposit, "Desde la cuenta").SelectOptionAsync(new SelectOptionValue { Label = "Banco X (DOP)" });
        await Field(deposit, "Monto que sale (DOP)").FillAsync("6100");
        await Field(deposit, "Monto que llega (USD)").FillAsync("100");
        await Expect(deposit.Locator("#movement-rate")).ToContainTextAsync("1 USD = 61.00 DOP");
        await tab.ShotAsync("cuentas-transferencia-entre-monedas", deposit);
        await Button(deposit, "Guardar").ClickAsync();
        await Expect(deposit).ToBeHiddenAsync();

        await Expect(page.Locator(".account-summary .stat-card")).ToContainTextAsync("US$ 100.00");
        var row = page.Locator(".statement__row").First;
        await Expect(row).ToContainTextAsync("Transferencia desde Banco X");
        await Expect(row).ToContainTextAsync("RD$ 6,100.00");
        await Expect(row).ToContainTextAsync("1 USD = 61.00 DOP");

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task Accounts_FitAPhone()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 360, height: 800);
        await tab.RegisterAsync();
        var page = tab.Page;

        await CreateAccountAsync(tab, "Banco X", "10000");
        await Expect(page.Locator(".account-card").First).ToBeVisibleAsync();
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"), "/cuentas se desborda en 360 px");
        await tab.ShotAsync("cuentas-movil", fullPage: true);

        await OpenAccountAsync(tab, "Banco X");
        await Expect(page.Locator(".statement__row").First).ToBeVisibleAsync();
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"), "/cuentas/{id} se desborda en 360 px");
        await tab.ShotAsync("cuentas-detalle-movil", fullPage: true);

        Assert.Empty(tab.ConsoleErrors);
    }
}
