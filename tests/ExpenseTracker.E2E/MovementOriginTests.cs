using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Origin of money and confirmation of movements (phase 18).</summary>
[Collection(E2ECollection.Name)]
public class MovementOriginTests
{
    private readonly AppFixture _app;

    public MovementOriginTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Button(ILocator scope, string name)
        => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Button(IPage page, string name)
        => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Field(ILocator scope, string label)
        => scope.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static async Task AddRecurringAsync(Tab tab, string name, string amount)
    {
        var page = tab.Page;
        await tab.GotoAsync("/gastos");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { Name = "Recurrentes" }),
            Button(page, "Nuevo recurrente").First);
        var dialog = Dialog(page, "Nuevo gasto recurrente");
        await Tab.ClickUntilAsync(Button(page, "Nuevo recurrente").First, dialog);
        await Field(dialog, "Nombre").FillAsync(name);
        await Field(dialog, "Monto").FillAsync(amount);
        await Field(dialog, "Monto").PressAsync("Tab");
        await Field(dialog, "Categoría").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Button(dialog, "Guardar").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task ARecurringExpense_IsOnlyExpected_UntilTheUserConfirmsIt()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        await AddRecurringAsync(tab, "Netflix", "605");
        await tab.GotoAsync("/gastos");

        // Its first occurrence is today: it asks to be confirmed, and nothing was spent yet.
        var toConfirm = page.Locator(".to-confirm");
        await Expect(toConfirm).ToContainTextAsync("Netflix");
        await tab.ShotAsync("gastos-por-confirmar", fullPage: true);

        var form = Dialog(page, "Confirmar gasto");
        await Tab.ClickUntilAsync(Button(toConfirm, "Confirmar Netflix"), form);
        await Expect(Field(form, "Nombre")).ToHaveValueAsync("Netflix");
        await tab.ShotAsync("gasto-confirmar", form);
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        await Expect(toConfirm).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Netflix" })).ToBeVisibleAsync();

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task SkippingAnOccurrence_RemovesItFromTheList_AndTheToastUndoesIt()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        await AddRecurringAsync(tab, "Gimnasio", "1500");
        await tab.GotoAsync("/gastos");
        var toConfirm = page.Locator(".to-confirm");
        await Expect(toConfirm).ToContainTextAsync("Gimnasio");

        await Tab.ClickUntilAsync(Button(toConfirm, "Omitir Gimnasio"), page.GetByText("omitido este mes"));
        await Expect(toConfirm).ToHaveCountAsync(0);

        await Button(page, "Deshacer").ClickAsync();
        await Expect(toConfirm).ToContainTextAsync("Gimnasio");

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task AnExpense_ChoosesWhereTheMoneyCameFrom_AndTheBalanceFollows()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;

        await tab.GotoAsync("/gastos");
        var dialog = Dialog(page, "Nuevo gasto");
        await Tab.ClickUntilAsync(Button(page, "Nuevo gasto").First, dialog);

        // A new user starts with a cash account: it is already chosen.
        await Expect(Button(dialog, "Efectivo")).ToBeVisibleAsync();
        await Expect(Button(dialog, "Cuenta")).ToBeVisibleAsync();
        await Field(dialog, "Nombre").FillAsync("Super");
        await Field(dialog, "Monto").FillAsync("2000");
        await Field(dialog, "Monto").PressAsync("Tab");
        await Field(dialog, "Categoría").SelectOptionAsync(new SelectOptionValue { Label = "Comida" });
        await tab.ShotAsync("gasto-origen", dialog);
        await Button(dialog, "Guardar").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await tab.GotoAsync("/cuentas");
        await Expect(page.GetByText("-RD$ 2,000.00").First).ToBeVisibleAsync();

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task AnIncome_EntersAnAccount_AndFitsAMobileScreen()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 390, height: 800);
        await tab.RegisterAsync();
        var page = tab.Page;

        await tab.GotoAsync("/ingresos");
        await Tab.ClickUntilAsync(page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { Name = "Ingresos del mes" }), Button(page, "Nuevo ingreso").First);
        var form = Dialog(page, "Nuevo ingreso");
        await Tab.ClickUntilAsync(Button(page, "Nuevo ingreso").First, form);
        await Field(form, "Descripción").FillAsync("Bono");
        await Field(form, "Monto").FillAsync("5000");
        await Field(form, "Monto").PressAsync("Tab");
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Bono" })).ToBeVisibleAsync();
        var overflow = await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth");
        Assert.False(overflow);
        await tab.ShotAsync("ingreso-movil", fullPage: true);

        Assert.Empty(tab.ConsoleErrors);
    }
}
