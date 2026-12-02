using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Debts (phase 20): loans and mortgages; each payment leaves from an account and its interest/principal split can be corrected.</summary>
[Collection(E2ECollection.Name)]
public class DebtPaymentsTests
{
    private readonly AppFixture _app;

    public DebtPaymentsTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Field(ILocator scope, string label)
        => scope.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static ILocator Button(ILocator scope, string name)
        => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    [E2EFact]
    public async Task Debts_AreLoansOrMortgages_PaymentsLeaveFromAnAccount_AndTheSplitCanBeCorrected()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 390, height: 800);
        await tab.RegisterAsync();
        var page = tab.Page;

        await tab.GotoAsync("/deudas");
        var form = Dialog(page, "Nueva deuda");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Nueva deuda" }).First, form);
        var types = await Field(form, "Tipo").Locator("option").AllInnerTextsAsync();
        Assert.Equal(new[] { "Préstamo", "Hipoteca" }, types);
        await Field(form, "Nombre").FillAsync("Préstamo personal");
        await Field(form, "Monto original").FillAsync("100000");
        await Field(form, "Monto original").PressAsync("Tab");
        await Field(form, "Cuota mensual").FillAsync("5000");
        await Field(form, "Cuota mensual").PressAsync("Tab");
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Préstamo personal" }).First.ClickAsync();
        await page.WaitForURLAsync(new Regex(@"/deudas/\d+$"));

        // An installment leaves from an account.
        var panel = Dialog(page, "Registrar pago");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Registrar pago" }).First, panel);
        await Expect(Field(panel, "Desde qué cuenta")).ToBeVisibleAsync();
        await tab.ShotAsync("deuda-pago-cuota", panel);
        await Button(panel, "Registrar").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();
        var payment = page.Locator("li.payment-row");
        await Expect(payment).ToHaveCountAsync(1);

        // The split is corrected to what the bank says; the principal is what is left.
        await payment.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new Regex("^Corregir interés y capital") }).ClickAsync();
        var split = Dialog(page, "Corregir interés y capital");
        await Field(split, "Interés").FillAsync("1500");
        await Field(split, "Interés").PressAsync("Tab");
        await Expect(split.Locator("#split-principal")).ToContainTextAsync("RD$ 3,500.00");
        await tab.ShotAsync("deuda-corregir-division", split);
        await Button(split, "Guardar").ClickAsync();
        await Expect(split).ToBeHiddenAsync();
        await Expect(payment).ToContainTextAsync("RD$ 1,500.00");
        await Expect(page.Locator("#debt-interest-paid")).ToContainTextAsync("RD$ 1,500.00");

        // An extra payment to the principal says what it saves.
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Registrar pago" }).First, panel);
        await Button(panel, "Abono a capital").ClickAsync();
        await Field(panel, "Monto").FillAsync("20000");
        await Field(panel, "Monto").PressAsync("Tab");
        await Expect(panel.Locator(".debt-preview")).ToContainTextAsync("Terminarás de pagar");
        await tab.ShotAsync("deuda-abono-capital", panel);
        await Button(panel, "Registrar").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();
        await Expect(payment).ToHaveCountAsync(2);
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Costo de esta deuda" })).ToBeVisibleAsync();

        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth"));
        await tab.ShotAsync("deuda-detalle-fase20", fullPage: true);

        // Both payments are in the history of the account they came from.
        await tab.GotoAsync("/cuentas");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Efectivo" }).First.ClickAsync();
        await Expect(page.GetByText("Pago de deuda: Préstamo personal")).ToBeVisibleAsync();
        await Expect(page.GetByText("Abono a capital: Préstamo personal")).ToBeVisibleAsync();

        Assert.Empty(tab.ConsoleErrors);
    }
}
