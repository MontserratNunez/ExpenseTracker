using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Phase 23: the consumption and cash flow views of the estimates.</summary>
[Collection(E2ECollection.Name)]
public class ForecastCashFlowTests
{
    private readonly AppFixture _app;

    public ForecastCashFlowTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Field(ILocator dialog, string label) => dialog.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Button(ILocator scope, string name) => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    private static async Task AddCardPurchaseAsync(Tab tab, string amount)
    {
        var page = tab.Page;
        await tab.GotoAsync("/tarjetas");
        var card = Dialog(page, "Nueva tarjeta");
        await Tab.ClickUntilAsync(Button(page, "Nueva tarjeta").First, card);
        await Field(card, "Nombre").FillAsync("Visa Banco X");
        await Field(card, "Límite de crédito (DOP)").FillAsync("50000");
        await Field(card, "Límite de crédito (DOP)").PressAsync("Tab");
        await Button(card, "Guardar").ClickAsync();
        await Expect(card).ToBeHiddenAsync();

        await tab.GotoAsync("/gastos");
        var form = Dialog(page, "Nuevo gasto");
        await Tab.ClickUntilAsync(Button(page, "Nuevo gasto").First, form);
        await Field(form, "Nombre").FillAsync("Laptop");
        await Field(form, "Monto").FillAsync(amount);
        await Field(form, "Monto").PressAsync("Tab");
        await Field(form, "Categoría").SelectOptionAsync(new SelectOptionValue { Label = "Otros" });
        await Button(form, "Tarjeta").ClickAsync();
        await Expect(Field(form, "Tarjeta")).ToBeVisibleAsync();
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task ACardPurchase_LeavesTheAccountsWhenTheCardIsPaid_AndTheNegativeBalanceIsAnnounced()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;
        await AddCardPurchaseAsync(tab, "4000");

        await tab.GotoAsync("/estimaciones");
        await Expect(page.GetByText("Variables: mediana de los últimos 3 meses, sin gastos extraordinarios.")).ToBeVisibleAsync();
        await Expect(Button(page, "Consumo")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator(".forecast-card")).ToHaveCountAsync(3);

        var table = page.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Flujo de caja mes a mes" });
        await Tab.ClickUntilAsync(Button(page, "Flujo de caja"), table);
        await Expect(Button(page, "Flujo de caja")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.Locator(".forecast-card")).ToHaveCountAsync(0);

        // Nothing in the accounts and a card to pay: the balance ends below zero.
        await Expect(page.Locator("main")).ToContainTextAsync(new Regex("tus cuentas podrían quedar en"));
        await Expect(page.Locator(".flow-chart__in")).ToHaveCountAsync(12);
        await Expect(page.Locator(".flow-chart__out")).ToHaveCountAsync(12);
        await Expect(page.Locator(".flow-chart__dot--negative")).ToHaveCountAsync(12);

        var rows = table.Locator("tbody tr");
        await Expect(rows).ToHaveCountAsync(12);
        await Expect(rows.Last.Locator("td").Last).ToContainTextAsync("4,000.00");
        await Expect(rows.Last.GetByLabel("Saldo negativo")).ToBeVisibleAsync();
        await tab.ShotAsync("estimaciones-flujo", fullPage: true);

        // The next month alone.
        await Button(page, "Próximo mes").ClickAsync();
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(page.Locator(".flow-chart__in")).ToHaveCountAsync(1);

        await Tab.ClickUntilAsync(Button(page, "Consumo"), page.Locator(".forecast-card").First);

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task ThePlan_IsShownAsTheReferenceOfEachCategory_AndTheFlowFitsAPhone()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        var editor = await tab.OpenPlanEditorAsync();
        await editor.GetByLabel("Valor de Comida").FillAsync("10000");
        await editor.GetByLabel("Valor de Comida").PressAsync("Tab");
        await Button(editor, "Guardar plan").ClickAsync();
        await Expect(editor).ToBeHiddenAsync();

        await tab.GotoAsync("/estimaciones");
        var nextYear = page.Locator(".forecast-card").Nth(2);
        await Tab.ClickUntilAsync(
            nextYear.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Ver desglose" }),
            nextYear.GetByRole(AriaRole.Heading, new LocatorGetByRoleOptions { Name = "Por categoría" }));
        var food = nextYear.Locator(".forecast-list__plan");
        await Expect(food).ToContainTextAsync("Estimado RD$ 120,000.00");
        await Expect(food).ToContainTextAsync("Plan RD$ 120,000.00");
        await tab.ShotAsync("estimaciones-plan-por-categoria", fullPage: true);

        await page.SetViewportSizeAsync(360, 800);
        var table = page.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Flujo de caja mes a mes" });
        await Tab.ClickUntilAsync(Button(page, "Flujo de caja"), table);
        var overflow = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth");
        await tab.ShotAsync("estimaciones-flujo-movil", fullPage: true);
        Assert.False(overflow, "El flujo de caja se desborda en 360 px");

        Assert.Empty(tab.ConsoleErrors);
    }
}
