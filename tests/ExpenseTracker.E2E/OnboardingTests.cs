using Microsoft.Data.SqlClient;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ExpenseTracker.E2E;

/// <summary>Phase 25: first visit help and the assistant to adjust the balances of migrated accounts.</summary>
[Collection(E2ECollection.Name)]
public class OnboardingTests
{
    private readonly AppFixture _app;

    public OnboardingTests(AppFixture app) => _app = app;

    [E2EFact]
    public async Task Accounts_Cards_AndPlan_ExplainThemselvesOnlyTheFirstTime()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 390, height: 800);
        await tab.RegisterAsync();
        var help = tab.Page.Locator(".first-visit-help");

        foreach (var url in new[] { "/cuentas", "/tarjetas", "/plan" })
        {
            await tab.GotoAsync(url);
            await Expect(help).ToBeVisibleAsync();
            await tab.Page.WaitForTimeoutAsync(800);
            await tab.ShotAsync($"ayuda-{url.Trim('/')}", fullPage: true);

            await tab.Page.ReloadAsync();
            await tab.Page.WaitForTimeoutAsync(1500);
            await Expect(help).ToHaveCountAsync(0);
        }

        Assert.Empty(tab.ConsoleErrors);
    }

    [E2EFact]
    public async Task MigratedAccounts_AreAdjustedToTheirRealBalance()
    {
        await using var tab = await Tab.OpenAsync(_app, width: 1280, height: 900);
        await tab.RegisterAsync();
        var page = tab.Page;
        await FlagNewestAccountAsMigratedAsync();

        await tab.GotoAsync("/");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Ajustar ahora" }).ClickAsync();

        var field = page.GetByLabel("Saldo real de Cuenta principal (migrada) (DOP)");
        var done = page.GetByText("No quedan cuentas por ajustar.");
        await Expect(field).ToBeVisibleAsync();
        // The circuit may not be connected yet.
        await page.WaitForTimeoutAsync(1500);
        await tab.ShotAsync("ajustar-saldos", fullPage: true);
        await field.FillAsync("12430");
        await field.PressAsync("Tab");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Guardar saldo" }).ClickAsync();
        await Expect(done).ToBeVisibleAsync();

        await tab.GotoAsync("/cuentas");
        await Expect(page.Locator("main")).ToContainTextAsync("RD$ 12,430.00");
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Ajustar ahora" })).ToHaveCountAsync(0);

        Assert.Empty(tab.ConsoleErrors);
    }

    // The tests of the collection run one at a time: the newest account is the one of the user just registered.
    private static async Task FlagNewestAccountAsMigratedAsync()
    {
        await using var connection = new SqlConnection($@"Server=(localdb)\MSSQLLocalDB;Database={AppFixture.DatabaseName};Trusted_Connection=True;TrustServerCertificate=True");
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "UPDATE Accounts SET Name = N'Cuenta principal (migrada)', NeedsBalanceReview = 1 WHERE Id = (SELECT MAX(Id) FROM Accounts)", connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
