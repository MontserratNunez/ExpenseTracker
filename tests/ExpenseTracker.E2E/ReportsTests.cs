using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Phase 24: reports, reconciliation and month close.</summary>
[Collection(E2ECollection.Name)]
public class ReportsTests
{
    private readonly AppFixture _app;

    public ReportsTests(AppFixture app) => _app = app;

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = name });

    private static ILocator Field(ILocator dialog, string label) => dialog.GetByLabel(label, new LocatorGetByLabelOptions { Exact = true });

    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name, Exact = true });

    private static ILocator Button(ILocator scope, string name) => scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = name, Exact = true });

    private static DateTime LastMonth => new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1).AddDays(4);

    private static async Task AddExpenseAsync(Tab tab, string name, string amount, DateTime? date = null)
    {
        var page = tab.Page;
        await tab.GotoAsync("/gastos");
        var form = Dialog(page, "Nuevo gasto");
        await Tab.ClickUntilAsync(Button(page, "Nuevo gasto").First, form);
        await Field(form, "Nombre").FillAsync(name);
        await Field(form, "Monto").FillAsync(amount);
        await Field(form, "Monto").PressAsync("Tab");
        await Field(form, "Categoría").SelectOptionAsync(new SelectOptionValue { Label = "Comida" });
        if (date is { } day)
        {
            await Field(form, "Fecha").FillAsync(day.ToString("yyyy-MM-dd"));
            await Field(form, "Fecha").PressAsync("Tab");
        }

        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();
    }

    // The prerendered page loads again once the circuit connects, and dialogs fade in: wait before the picture.
    private static async Task SettledShotAsync(Tab tab, string name, bool fullPage = false)
    {
        await tab.Page.WaitForTimeoutAsync(1500);
        await Expect(tab.Page.Locator(".skeleton")).ToHaveCountAsync(0);
        await tab.ShotAsync(name, fullPage: fullPage);
    }

    private static Task<bool> OverflowsAsync(IPage page)
        => page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth");

    [E2EFact]
    public async Task Reports_BreakDownWhatWasUsed_ByCategoryAndOrigin_AndExportCsv()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;
        await AddExpenseAsync(tab, "Supermercado", "1250.50");

        await tab.GotoAsync("/reportes");
        var report = page.Locator("section[aria-labelledby='report-title']");
        await Expect(report).ToContainTextAsync("RD$ 1,250.50");
        await Expect(report.Locator("tbody tr")).ToContainTextAsync(new[] { "Comida" });
        await SettledShotAsync(tab, "reportes-categorias", fullPage: true);

        await Tab.ClickUntilAsync(Button(page, "¿Con qué pagué?"), report.GetByRole(AriaRole.Heading, new LocatorGetByRoleOptions { Name = "¿Con qué pagué?" }));
        await Expect(report.Locator("tbody tr")).ToContainTextAsync(new[] { "Efectivo" });

        var download = await page.RunAndWaitForDownloadAsync(() => Button(report, "Exportar CSV").ClickAsync());
        Assert.StartsWith("reporte-origin-", download.SuggestedFilename);
        var csv = await File.ReadAllTextAsync(await download.PathAsync());
        Assert.Contains("Origen,Monto,% del total", csv);
        Assert.Contains("Efectivo,1250.5", csv);

        foreach (var name in new[] { "Costo de deudas", "Tasa de ahorro", "Patrimonio", "Diferencias cambiarias" })
        {
            await Button(page, name).ClickAsync();
            await Expect(report.GetByRole(AriaRole.Heading, new LocatorGetByRoleOptions { Name = name })).ToBeVisibleAsync();
        }

        await page.SetViewportSizeAsync(360, 800);
        await Button(page, "Tasa de ahorro").ClickAsync();
        await SettledShotAsync(tab, "reportes-movil", fullPage: true);
        Assert.False(await OverflowsAsync(page), "Reportes se desborda en 360 px");

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task ReconcilingAnAccount_ShowsTheDifference_AndCreatesTheAdjustment()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;
        await AddExpenseAsync(tab, "Colmado", "300");

        await tab.GotoAsync("/cuentas");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Efectivo" }).First.ClickAsync();
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Conciliar" }).ClickAsync();

        var check = page.GetByLabel("Conciliado: Colmado");
        await Expect(check).ToBeVisibleAsync();
        await Expect(page.Locator("main")).ToContainTextAsync("Saldo calculado a esa fecha: -RD$ 300.00");

        var statement = page.GetByLabel("Saldo del estado (DOP)");
        var adjust = Button(page, "Crear ajuste por la diferencia");
        // The circuit may not be connected yet: type until the difference shows.
        for (var attempt = 0; attempt < 10 && !await adjust.IsVisibleAsync(); attempt++)
        {
            await statement.FillAsync("");
            await statement.FillAsync("500");
            await page.WaitForTimeoutAsync(500);
        }

        await Expect(page.Locator("main")).ToContainTextAsync("Diferencia: RD$ 800.00");
        await check.CheckAsync();
        await SettledShotAsync(tab, "conciliar-cuenta", fullPage: true);
        await adjust.ClickAsync();

        await Expect(page.Locator("main")).ToContainTextAsync("Saldo calculado a esa fecha: RD$ 500.00");
        await Expect(page.Locator("main")).ToContainTextAsync("El saldo coincide.");
        await page.ReloadAsync();
        await Expect(page.GetByLabel("Conciliado: Colmado")).ToBeCheckedAsync();

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task ReconcilingACard_SuggestsWhatIsMissing()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 390, height: 800);
        await tab.RegisterAsync();
        var page = tab.Page;

        await tab.GotoAsync("/tarjetas");
        var form = Dialog(page, "Nueva tarjeta");
        await Tab.ClickUntilAsync(Button(page, "Nueva tarjeta").First, form);
        await Field(form, "Nombre").FillAsync("Visa Banco X");
        await Field(form, "Límite de crédito (DOP)").FillAsync("50000");
        await Field(form, "Límite de crédito (DOP)").PressAsync("Tab");
        await Button(form, "Guardar").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Visa Banco X" }).First.ClickAsync();
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Conciliar" }).ClickAsync();

        var statement = page.GetByLabel("Saldo al corte del estado");
        await Expect(statement).ToBeVisibleAsync();
        var result = page.GetByText("puede faltar registrar un cargo del banco");
        for (var attempt = 0; attempt < 10 && !await result.IsVisibleAsync(); attempt++)
        {
            await statement.FillAsync("");
            await statement.FillAsync("150");
            await Button(page, "Comparar").ClickAsync();
            await page.WaitForTimeoutAsync(500);
        }

        await Expect(result).ToBeVisibleAsync();
        await SettledShotAsync(tab, "conciliar-tarjeta", fullPage: true);
        Assert.False(await OverflowsAsync(page), "Conciliar tarjeta se desborda en 390 px");
        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task ClosingLastMonth_ThenChangingIt_AsksFirst_AndMarksItReopened()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;
        await AddExpenseAsync(tab, "Compra del mes pasado", "1000", LastMonth);

        await tab.GotoAsync("/");
        var propose = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Cerrar el mes" });
        await Expect(propose).ToBeVisibleAsync();
        await SettledShotAsync(tab, "inicio-proponer-cierre", fullPage: true);
        await propose.ClickAsync();

        var closes = page.Locator("section[aria-labelledby='closes-title']");
        await Tab.ClickUntilAsync(Button(closes, "Cerrar mes"), closes.Locator("tbody tr"));
        await Expect(closes.Locator("tbody tr")).ToContainTextAsync(new[] { "RD$ 1,000.00" });
        await Expect(closes).Not.ToContainTextAsync("Reabierto");

        // A new expense dated in the closed month: asked first.
        await tab.GotoAsync("/gastos");
        var form = Dialog(page, "Nuevo gasto");
        await Tab.ClickUntilAsync(Button(page, "Nuevo gasto").First, form);
        await Field(form, "Nombre").FillAsync("Olvidado");
        await Field(form, "Monto").FillAsync("250");
        await Field(form, "Monto").PressAsync("Tab");
        await Field(form, "Categoría").SelectOptionAsync(new SelectOptionValue { Label = "Comida" });
        await Field(form, "Fecha").FillAsync(LastMonth.ToString("yyyy-MM-dd"));
        await Field(form, "Fecha").PressAsync("Tab");
        await Button(form, "Guardar").ClickAsync();

        var question = Dialog(page, "Mes cerrado");
        await Expect(question).ToContainTextAsync("está cerrado. Este cambio modificará sus reportes.");
        await SettledShotAsync(tab, "mes-cerrado-confirmar");

        // Declining keeps the form with what was typed.
        await Button(question, "Cancelar").ClickAsync();
        await Expect(question).ToBeHiddenAsync();
        await Expect(Field(form, "Nombre")).ToHaveValueAsync("Olvidado");

        await Button(form, "Guardar").ClickAsync();
        await Button(question, "Cambiar de todos modos").ClickAsync();
        await Expect(form).ToBeHiddenAsync();

        await tab.GotoAsync("/reportes");
        await Expect(closes).ToContainTextAsync("Reabierto");
        await Expect(closes.Locator("tbody tr")).ToContainTextAsync(new[] { new Regex("RD\\$ 1,250\\.00") });
        await SettledShotAsync(tab, "reportes-mes-reabierto", fullPage: true);

        Assert.Empty(tab.ConsoleErrors);
    }
}
