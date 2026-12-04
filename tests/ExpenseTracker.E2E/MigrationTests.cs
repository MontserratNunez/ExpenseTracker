using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Infrastructure.Persistence.Context;
using ExpenseTracker.Infrastructure.Persistence.Seed;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ExpenseTracker.E2E;

/// <summary>
/// Phase 25: a database with data of the first model is migrated to the current one. It needs SQL Server LocalDB, so it
/// runs with the other E2E tests, against its own database.
/// </summary>
public class MigrationTests
{
    private const string Database = "ExpenseTrackerMigrationE2E";
    private static readonly string Connection = $@"Server=(localdb)\MSSQLLocalDB;Database={Database};Trusted_Connection=True;TrustServerCertificate=True";

    private sealed class NoUser : ICurrentUserService
    {
        public string UserId => string.Empty;
    }

    // Data as the first version of the app saved it. @m0 is the first day of the month three months ago.
    private const string LegacyData = @"
DECLARE @u nvarchar(450) = N'legacy', @now datetime2 = '2026-01-01';
DECLARE @m0 date = DATEADD(month, -3, DATEFROMPARTS(YEAR(SYSDATETIME()), MONTH(SYSDATETIME()), 1));
INSERT INTO UserSettings (BaseCurrency, CultureName, MonthStartDay, CreatedAtUtc, UserId) VALUES ('DOP', 'es-DO', 1, @now, @u);
INSERT INTO Categories (Name, Color, IsSavings, IsActive, CreatedAtUtc, UserId) VALUES (N'Comida', '#E67E22', 0, 1, @now, @u), (N'Ahorro', '#2ECC71', 1, 1, @now, @u);
DECLARE @food int = (SELECT Id FROM Categories WHERE Name = N'Comida'), @save int = (SELECT Id FROM Categories WHERE Name = N'Ahorro');
INSERT INTO Expenses (Name, Amount, Currency, AmountInBase, [Type], [Date], Frequency, EndDate, CategoryId, IsActive, CreatedAtUtc, UserId) VALUES
 (N'Supermercado', 1000, 'DOP', 1000, 'OneTime', @m0, NULL, NULL, @food, 1, @now, @u),
 (N'Internet', 200, 'DOP', 200, 'Recurring', @m0, 'Monthly', NULL, @food, 1, @now, @u),
 (N'Guardado', 5000, 'DOP', 5000, 'OneTime', @m0, NULL, NULL, @save, 1, @now, @u);
INSERT INTO Goals (Name, TargetAmount, Period, StartDate, EndDate, CategoryId, IsActive, CreatedAtUtc, UserId) VALUES (N'Fondo', 20000, 'Annual', @m0, DATEADD(year, 1, @m0), @save, 1, @now, @u);
INSERT INTO Debts (Name, DebtType, OriginalAmount, AnnualInterestRate, InitialPaidAmount, MonthlyPayment, PaymentDay, StartDate, Currency, IsClosed, CreatedAtUtc, UserId) VALUES
 (N'Visa vieja', 'CreditCard', 10000, 24, 1000, 500, 5, @m0, 'DOP', 0, @now, @u),
 (N'Carro', 'CarLoan', 50000, 12, 0, 2000, 5, @m0, 'DOP', 0, @now, @u);
INSERT INTO DebtPayments (DebtId, Amount, [Date], InterestPortion, PrincipalPortion, CreatedAtUtc, UserId)
SELECT Id, CASE Name WHEN N'Carro' THEN 2000 ELSE 500 END, @m0, CASE Name WHEN N'Carro' THEN 500 ELSE 100 END,
       CASE Name WHEN N'Carro' THEN 1500 ELSE 400 END, @now, @u FROM Debts;";

    [E2EFact]
    public async Task LegacyData_IsConverted_KeepsTheHistory_AndRunningAgainChangesNothing()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(Connection).Options;
        await using var context = new AppDbContext(options, new NoUser());
        await context.Database.EnsureDeletedAsync();
        try
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync("20261118142458_InitialCreate");
            await ExecuteAsync(LegacyData);

            await migrator.MigrateAsync();

            // Monthly spending: expenses plus loan payments. Savings and card payments are no longer spending.
            Assert.Equal(new[] { 3200m, 200m, 200m, 200m }, await ColumnAsync<decimal>(@"
                SELECT SUM(x.v) FROM (SELECT [Date] AS d, AmountInBase AS v FROM Expenses
                                      UNION ALL SELECT [Date], Amount FROM DebtPayments) x
                GROUP BY YEAR(x.d), MONTH(x.d) ORDER BY YEAR(x.d), MONTH(x.d)"));

            Assert.Equal(new[] { "Ahorros (migrado)", "Cuenta principal (migrada)" },
                await ColumnAsync<string>("SELECT Name FROM Accounts WHERE NeedsBalanceReview = 1 ORDER BY Name"));
            Assert.Equal(5000m, (await ColumnAsync<decimal>("SELECT AmountTo FROM Transfers")).Single());
            Assert.Equal(0, (await ColumnAsync<int>("SELECT COUNT(*) FROM Categories WHERE Name = N'Ahorro'")).Single());
            Assert.Equal("AccountBalance", (await ColumnAsync<string>("SELECT TrackingMode FROM Goals")).Single());

            Assert.Equal("Visa vieja", (await ColumnAsync<string>("SELECT Name FROM CreditCards WHERE NeedsReview = 1 AND StatementDay = 1 AND DueDay = 1")).Single());
            // What was owed before (10,000 - 1,000 - 400) is what is owed now.
            Assert.Equal(8600m, (await ColumnAsync<decimal>(@"
                SELECT b.OpeningBalance - (SELECT SUM(p.AmountCredited) FROM CreditCardPayments p WHERE p.CreditCardBalanceId = b.Id)
                FROM CreditCardBalances b")).Single());
            Assert.Equal("Carro:Loan", (await ColumnAsync<string>("SELECT Name + ':' + DebtType FROM Debts")).Single());
            Assert.Equal(0, (await ColumnAsync<int>("SELECT COUNT(*) FROM DebtPayments WHERE FromAccountId IS NULL")).Single());

            var before = await CountsAsync();
            await context.Database.ExecuteSqlRawAsync(LegacyDataScript.Sql);
            Assert.Equal(before, await CountsAsync());
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    private static Task<List<int>> CountsAsync()
        => ColumnAsync<int>(@"
            SELECT COUNT(*) FROM Accounts UNION ALL SELECT COUNT(*) FROM Transfers UNION ALL SELECT COUNT(*) FROM Expenses
            UNION ALL SELECT COUNT(*) FROM CreditCards UNION ALL SELECT COUNT(*) FROM CreditCardPayments
            UNION ALL SELECT COUNT(*) FROM Debts UNION ALL SELECT COUNT(*) FROM DebtPayments UNION ALL SELECT COUNT(*) FROM GoalAccounts");

    private static async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<T>> ColumnAsync<T>(string sql)
    {
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<T>();
        while (await reader.ReadAsync())
            values.Add(reader.GetFieldValue<T>(0));

        return values;
    }
}
