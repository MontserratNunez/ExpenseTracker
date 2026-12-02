using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Credit cards (phase 19): a purchase raises the debt and the spending once; paying the card is a transfer.</summary>
[Collection(E2ECollection.Name)]
public class CreditCardsTests
{
    private readonly AppFixture _app;

    public CreditCardsTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Button(ILocator scope, string name)
        => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Button(IPage page, string name)
        => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Field(ILocator scope, string label)
        => scope.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static async Task AddCardAsync(Tab tab, string name, string limit)
    {
        var page = tab.Page;
        await tab.GotoAsync("/tarjetas");
        var dialog = Dialog(page, "Nueva tarjeta");
        await Tab.ClickUntilAsync(Button(page, "Nueva tarjeta").First, dialog);
        await Field(dialog, "Nombre").FillAsync(name);
        await Field(dialog, "Emisor (opcional)").FillAsync("Banco X");
        await Field(dialog, "Límite de crédito (DOP)").FillAsync(limit);
        await Field(dialog, "Límite de crédito (DOP)").PressAsync("Tab");
        await tab.ShotAsync("tarjeta-formulario", dialog);
        await Button(dialog, "Guardar").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task APurchaseWithACard_RaisesTheDebtAndTheSpendingOnce_AndPayingItIsNotSpentAgain()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        await AddCardAsync(tab, "Visa Banco X", "50000");
        var card = page.Locator("article.credit-card").Filter(new LocatorFilterOptions { HasText = "Visa Banco X" });
        await Expect(card).ToContainTextAsync("Banco X");
        await Expect(card).ToContainTextAsync("RD$ 50,000.00");   // everything is available
        await tab.ShotAsync("tarjetas-lista", fullPage: true);

        // The purchase is registered in Gastos, choosing the card as the way of paying.
        await tab.GotoAsync("/gastos");
        var form = Dialog(page, "Nuevo gasto");
        await Tab.ClickUntilAsync(Button(page, "Nuevo gasto").First, form);
        await Field(form, "Nombre").FillAsync("Laptop");
        await Field(form, "Monto").FillAsync("4000");
        await Field(form, "Monto").PressAsync("Tab");
        await Field(form, "Categoría").SelectOptionAsync(new SelectOptionValue { Label = "Otros" });
        await Button(form, "Tarjeta").ClickAsync();
        await Expect(Field(form, "Tarjeta")).ToBeVisibleAsync();
        await tab.ShotAsync("gasto-con-tarjeta", form);
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        var row = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Laptop" });
        await Expect(row).ToContainTextAsync("Tarjeta");
        var spent = page.Locator(".exp-totals > div").Filter(new LocatorFilterOptions { HasText = "Gastado" });
        await Expect(spent).ToContainTextAsync("RD$ 4,000.00");

        // The card owes it.
        await tab.GotoAsync("/tarjetas");
        await Expect(card.Locator(".credit-card__debt")).ToContainTextAsync("RD$ 4,000.00");

        // Paying it is a transfer: the debt is gone and the spending stays the same.
        var pay = Dialog(page, "Pagar tarjeta");
        await Tab.ClickUntilAsync(Button(card, "Pagar Visa Banco X en DOP"), pay);
        await tab.ShotAsync("tarjeta-pagar", pay);
        await Button(pay, "Pagar").ClickAsync();
        await Expect(pay).ToBeHiddenAsync();
        await Expect(card.Locator(".credit-card__debt")).ToContainTextAsync("RD$ 0.00");

        await tab.GotoAsync("/gastos");
        await Expect(spent).ToContainTextAsync("RD$ 4,000.00");   // not RD$ 8,000.00
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Pago" })).ToHaveCountAsync(0);

        // The payment is in the history of the account it came from.
        await tab.GotoAsync("/cuentas");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Efectivo" }).First.ClickAsync();
        await Expect(page.GetByText("Pago de tarjeta: Visa Banco X")).ToBeVisibleAsync();

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task TheCardDetail_ShowsTheCycle_TheBankCharges_AndFitsAMobileScreen()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 390, height: 800);
        await tab.RegisterAsync();
        var page = tab.Page;

        await AddCardAsync(tab, "Mastercard", "30000");
        var card = page.Locator("article.credit-card").Filter(new LocatorFilterOptions { HasText = "Mastercard" });
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Mastercard" }).First.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Mastercard", Level = 1 })).ToBeVisibleAsync();
        await Expect(page.Locator("#cycle-title")).ToContainTextAsync("Ciclo en curso");

        // What the bank charges is a real cost, shown in the cycle.
        var charge = Dialog(page, "Registrar cargo del banco");
        await Tab.ClickUntilAsync(Button(page, "Registrar cargo del banco"), charge);
        await Field(charge, "Qué cobró").FillAsync("Intereses");
        await Field(charge, "Monto (DOP)").FillAsync("850");
        await Field(charge, "Monto (DOP)").PressAsync("Tab");
        await Button(charge, "Guardar").ClickAsync();
        await Expect(charge).ToBeHiddenAsync();
        await Expect(page.GetByText("Cargo del banco: Intereses")).ToBeVisibleAsync();

        var overflow = await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth");
        Assert.False(overflow);
        await tab.ShotAsync("tarjeta-detalle-movil", fullPage: true);

        await tab.GotoAsync("/tarjetas");
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth"));
        await tab.ShotAsync("tarjetas-movil", fullPage: true);
        await Expect(card.Locator(".credit-card__debt")).ToContainTextAsync("RD$ 850.00");

        // No field for the number, the security code or the expiry.
        var form = Dialog(page, "Nueva tarjeta");
        await Tab.ClickUntilAsync(Button(page, "Nueva tarjeta").First, form);
        await Expect(form.GetByLabel("Número")).ToHaveCountAsync(0);
        await Expect(form.GetByLabel("CVV")).ToHaveCountAsync(0);
        await Expect(form.GetByLabel("Vencimiento")).ToHaveCountAsync(0);

        Assert.Empty(tab.ConsoleErrors);
    }
}
