using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Expenses and incomes become real: they say what they were paid with or where they arrived, and what only repeats
    /// becomes a template whose occurrences are confirmed one by one. The existing data is converted before the old
    /// columns are dropped, so the history of every month stays the same.
    /// </summary>
    /// <inheritdoc />
    public partial class AddMovementOrigin : Migration
    {
        private const string Today = "CAST(SYSDATETIME() AS date)";

        // 0..3000 steps: enough for any frequency from any start date.
        private const string Steps = "WITH n AS (SELECT 0 AS i UNION ALL SELECT i + 1 FROM n WHERE i < 3000)";

        /// <summary>Date of the n-th occurrence, always counted from the start so a day 31 comes back after a short month.</summary>
        private static string Nth(string frequency, string start, string n) => $@"CASE {frequency}
            WHEN 'Weekly' THEN DATEADD(day, 7 * {n}, {start})
            WHEN 'Biweekly' THEN DATEADD(day, 14 * {n}, {start})
            WHEN 'Monthly' THEN DATEADD(month, {n}, {start})
            WHEN 'Quarterly' THEN DATEADD(month, 3 * {n}, {start})
            WHEN 'SemiAnnual' THEN DATEADD(month, 6 * {n}, {start})
            WHEN 'Annual' THEN DATEADD(year, {n}, {start}) END";

        /// <summary>Rate to the base currency in force on a date (the first known one before that). Needs the settings joined as st.</summary>
        private static string Rate(string user, string currency, string date) => $@"CASE WHEN {currency} = st.BaseCurrency THEN CAST(1 AS decimal(18,6)) ELSE COALESCE(
            (SELECT TOP 1 x.RateToBase FROM ExchangeRates x WHERE x.UserId = {user} AND x.Currency = {currency} AND x.EffectiveFrom <= {date} ORDER BY x.EffectiveFrom DESC),
            (SELECT TOP 1 x.RateToBase FROM ExchangeRates x WHERE x.UserId = {user} AND x.Currency = {currency} ORDER BY x.EffectiveFrom ASC),
            CAST(1 AS decimal(18,6))) END";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------- 1. New structure (the old columns stay until the data has been converted) ----------

            migrationBuilder.AddColumn<string>(name: "PaymentMethod", table: "Expenses", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Unspecified");
            migrationBuilder.AddColumn<int>(name: "AccountId", table: "Expenses", type: "int", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "ChargedAmount", table: "Expenses", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
            migrationBuilder.AddColumn<int>(name: "CreditCardBalanceId", table: "Expenses", type: "int", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "ExchangeRateUsed", table: "Expenses", type: "decimal(18,6)", precision: 18, scale: 6, nullable: false, defaultValue: 1m);
            migrationBuilder.AddColumn<bool>(name: "IsExtraordinary", table: "Expenses", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "IsRefund", table: "Expenses", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<int>(name: "RecurringExpenseId", table: "Expenses", type: "int", nullable: true);
            migrationBuilder.AddColumn<DateOnly>(name: "OccurrenceDate", table: "Expenses", type: "date", nullable: true);

            migrationBuilder.AddColumn<bool>(name: "AutoConfirm", table: "IncomeSources", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<int>(name: "DefaultAccountId", table: "IncomeSources", type: "int", nullable: true);

            migrationBuilder.CreateTable(
                name: "Incomes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    AmountInBase = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ExchangeRateUsed = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    IncomeSourceId = table.Column<int>(type: "int", nullable: true),
                    OccurrenceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Incomes", x => x.Id);
                    table.ForeignKey("FK_Incomes_Accounts_AccountId", x => x.AccountId, "Accounts", "Id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("FK_Incomes_IncomeSources_IncomeSourceId", x => x.IncomeSourceId, "IncomeSources", "Id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecurringExpenses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Frequency = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    DefaultPaymentMethod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DefaultAccountId = table.Column<int>(type: "int", nullable: true),
                    DefaultCreditCardBalanceId = table.Column<int>(type: "int", nullable: true),
                    AutoConfirm = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringExpenses", x => x.Id);
                    table.ForeignKey("FK_RecurringExpenses_Accounts_DefaultAccountId", x => x.DefaultAccountId, "Accounts", "Id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("FK_RecurringExpenses_Categories_CategoryId", x => x.CategoryId, "Categories", "Id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SkippedOccurrences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecurringExpenseId = table.Column<int>(type: "int", nullable: true),
                    IncomeSourceId = table.Column<int>(type: "int", nullable: true),
                    OccurrenceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkippedOccurrences", x => x.Id);
                    table.ForeignKey("FK_SkippedOccurrences_IncomeSources_IncomeSourceId", x => x.IncomeSourceId, "IncomeSources", "Id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey("FK_SkippedOccurrences_RecurringExpenses_RecurringExpenseId", x => x.RecurringExpenseId, "RecurringExpenses", "Id", onDelete: ReferentialAction.Cascade);
                });

            // ---------- 2. Data ----------

            // Past incomes need an account to have arrived in. Whoever has any gets one, in the base currency, that
            // starts with the oldest of them: the app then asks to adjust its real balance.
            migrationBuilder.Sql($@"
                INSERT INTO Accounts (Name, AccountType, Purpose, Currency, OpeningBalance, OpeningDate, IsActive, CreatedAtUtc, UserId)
                SELECT N'Cuenta principal (migrada)', 'Bank', 'Operating', s.BaseCurrency, 0,
                       (SELECT MIN(d) FROM (SELECT o.[Date] AS d FROM OneTimeIncomes o WHERE o.UserId = s.UserId
                                            UNION ALL SELECT i.StartDate FROM IncomeSources i WHERE i.UserId = s.UserId AND i.IsActive = 1) x),
                       1, SYSUTCDATETIME(), s.UserId
                FROM UserSettings s
                WHERE (EXISTS (SELECT 1 FROM OneTimeIncomes o WHERE o.UserId = s.UserId)
                       OR EXISTS (SELECT 1 FROM IncomeSources i WHERE i.UserId = s.UserId AND i.IsActive = 1 AND i.StartDate <= {Today}))
                  AND NOT EXISTS (SELECT 1 FROM Accounts a WHERE a.UserId = s.UserId AND a.Name = N'Cuenta principal (migrada)');

                UPDATE i SET i.DefaultAccountId = a.Id
                FROM IncomeSources i
                INNER JOIN Accounts a ON a.UserId = i.UserId AND a.Name = N'Cuenta principal (migrada)';");

            // One-time incomes arrive in that account (in the base currency, with the original noted when it differed).
            migrationBuilder.Sql(@"
                INSERT INTO Incomes (Description, Amount, Currency, AmountInBase, ExchangeRateUsed, [Date], AccountId, IncomeSourceId, OccurrenceDate, CreatedAtUtc, UserId)
                SELECT CASE WHEN o.Currency <> st.BaseCurrency
                            THEN LEFT(o.Description, 160) + N' (' + o.Currency + N' ' + CONVERT(nvarchar(30), o.Amount) + N')'
                            ELSE o.Description END,
                       o.AmountInBase, st.BaseCurrency, o.AmountInBase, 1, o.[Date], a.Id, NULL, NULL, o.CreatedAtUtc, o.UserId
                FROM OneTimeIncomes o
                INNER JOIN UserSettings st ON st.UserId = o.UserId
                INNER JOIN Accounts a ON a.UserId = o.UserId AND a.Name = N'Cuenta principal (migrada)';");

            // The occurrences of the recurring sources that already happened were counted as income: they arrive now as
            // confirmed incomes, with the amount and frequency of the revision in force on each one.
            migrationBuilder.Sql($@"
                {Steps},
                rev AS (
                    SELECT r.IncomeSourceId, r.EffectiveFrom, r.Amount, r.Currency, r.Frequency,
                           LEAD(r.EffectiveFrom) OVER (PARTITION BY r.IncomeSourceId ORDER BY r.EffectiveFrom) AS NextFrom
                    FROM IncomeSourceRevisions r),
                occ AS (
                    SELECT s.Id AS SourceId, s.UserId, s.Name, s.EndDate, rv.Amount, rv.Currency, rv.EffectiveFrom, rv.NextFrom,
                           {Nth("rv.Frequency", "s.StartDate", "n.i")} AS [Date]
                    FROM IncomeSources s
                    INNER JOIN rev rv ON rv.IncomeSourceId = s.Id
                    CROSS JOIN n
                    WHERE s.IsActive = 1)
                INSERT INTO Incomes (Description, Amount, Currency, AmountInBase, ExchangeRateUsed, [Date], AccountId, IncomeSourceId, OccurrenceDate, CreatedAtUtc, UserId)
                SELECT o.Name + CASE WHEN o.Currency <> st.BaseCurrency THEN N' (' + o.Currency + N' ' + CONVERT(nvarchar(30), o.Amount) + N')' ELSE N'' END,
                       ROUND(o.Amount * {Rate("o.UserId", "o.Currency", "o.[Date]")}, 2), st.BaseCurrency,
                       ROUND(o.Amount * {Rate("o.UserId", "o.Currency", "o.[Date]")}, 2), 1, o.[Date], a.Id, o.SourceId, o.[Date], SYSUTCDATETIME(), o.UserId
                FROM occ o
                INNER JOIN UserSettings st ON st.UserId = o.UserId
                INNER JOIN Accounts a ON a.UserId = o.UserId AND a.Name = N'Cuenta principal (migrada)'
                WHERE o.[Date] <= {Today} AND o.[Date] >= o.EffectiveFrom AND (o.NextFrom IS NULL OR o.[Date] < o.NextFrom)
                  AND (o.EndDate IS NULL OR o.[Date] <= o.EndDate)
                OPTION (MAXRECURSION 3001);");

            // Recurring expenses become templates (the old row is remembered to copy its notes and remove it afterwards).
            migrationBuilder.Sql("ALTER TABLE RecurringExpenses ADD LegacyExpenseId int NULL;");
            migrationBuilder.Sql(@"
                INSERT INTO RecurringExpenses (Name, Amount, Currency, Frequency, StartDate, EndDate, CategoryId, DefaultPaymentMethod,
                                               DefaultAccountId, DefaultCreditCardBalanceId, AutoConfirm, IsActive, CreatedAtUtc, UserId, LegacyExpenseId)
                SELECT e.Name, e.Amount, e.Currency, e.Frequency, e.[Date], e.EndDate, e.CategoryId, 'Unspecified',
                       NULL, NULL, 0, e.IsActive, e.CreatedAtUtc, e.UserId, e.Id
                FROM Expenses e
                WHERE e.[Type] = 'Recurring' AND e.Frequency IS NOT NULL;");

            // Their occurrences up to today were counted as spent: they become confirmed expenses with no origin.
            migrationBuilder.Sql($@"
                {Steps},
                occ AS (
                    SELECT t.Id AS TemplateId, t.UserId, t.Name, t.Amount, t.Currency, t.CategoryId, t.EndDate, e.Notes,
                           {Nth("t.Frequency", "t.StartDate", "n.i")} AS [Date]
                    FROM RecurringExpenses t
                    INNER JOIN Expenses e ON e.Id = t.LegacyExpenseId
                    CROSS JOIN n
                    WHERE t.IsActive = 1)
                INSERT INTO Expenses (Name, Amount, Currency, AmountInBase, [Type], [Date], Frequency, EndDate, CategoryId, Notes, IsActive,
                                      CreatedAtUtc, UserId, PaymentMethod, AccountId, ChargedAmount, CreditCardBalanceId, ExchangeRateUsed,
                                      IsExtraordinary, IsRefund, RecurringExpenseId, OccurrenceDate)
                SELECT o.Name, o.Amount, o.Currency, ROUND(o.Amount * {Rate("o.UserId", "o.Currency", "o.[Date]")}, 2), 'OneTime', o.[Date], NULL, NULL,
                       o.CategoryId, o.Notes, 1, SYSUTCDATETIME(), o.UserId, 'Unspecified', NULL, NULL, NULL,
                       {Rate("o.UserId", "o.Currency", "o.[Date]")}, 0, 0, o.TemplateId, o.[Date]
                FROM occ o
                INNER JOIN UserSettings st ON st.UserId = o.UserId
                WHERE o.[Date] <= {Today} AND (o.EndDate IS NULL OR o.[Date] <= o.EndDate)
                OPTION (MAXRECURSION 3001);

                DELETE FROM Expenses WHERE [Type] = 'Recurring';");

            // The rate used by the expenses that were already one-time.
            migrationBuilder.Sql(@"
                UPDATE Expenses SET ExchangeRateUsed = CASE WHEN Amount > 0 THEN ROUND(AmountInBase / Amount, 6) ELSE 1 END
                WHERE RecurringExpenseId IS NULL;");

            // ---------- 3. The old structure goes away ----------

            migrationBuilder.Sql("ALTER TABLE RecurringExpenses DROP COLUMN LegacyExpenseId;");
            migrationBuilder.DropTable(name: "OneTimeIncomes");
            migrationBuilder.DropColumn(name: "Frequency", table: "Expenses");
            migrationBuilder.DropColumn(name: "Type", table: "Expenses");
            migrationBuilder.DropColumn(name: "IsActive", table: "Expenses");
            migrationBuilder.DropColumn(name: "EndDate", table: "Expenses");

            // ---------- 4. Indexes and relations (the unique ones need the data to be converted first) ----------

            migrationBuilder.CreateIndex(name: "IX_IncomeSources_DefaultAccountId", table: "IncomeSources", column: "DefaultAccountId");
            migrationBuilder.CreateIndex(name: "IX_Expenses_AccountId", table: "Expenses", column: "AccountId");
            migrationBuilder.CreateIndex(
                name: "IX_Expenses_RecurringExpenseId_OccurrenceDate", table: "Expenses",
                columns: new[] { "RecurringExpenseId", "OccurrenceDate" }, unique: true, filter: "[RecurringExpenseId] IS NOT NULL");
            migrationBuilder.CreateIndex(name: "IX_Incomes_AccountId", table: "Incomes", column: "AccountId");
            migrationBuilder.CreateIndex(
                name: "IX_Incomes_IncomeSourceId_OccurrenceDate", table: "Incomes",
                columns: new[] { "IncomeSourceId", "OccurrenceDate" }, unique: true, filter: "[IncomeSourceId] IS NOT NULL");
            migrationBuilder.CreateIndex(name: "IX_Incomes_UserId_Date", table: "Incomes", columns: new[] { "UserId", "Date" });
            migrationBuilder.CreateIndex(name: "IX_RecurringExpenses_CategoryId", table: "RecurringExpenses", column: "CategoryId");
            migrationBuilder.CreateIndex(name: "IX_RecurringExpenses_DefaultAccountId", table: "RecurringExpenses", column: "DefaultAccountId");
            migrationBuilder.CreateIndex(name: "IX_RecurringExpenses_UserId_StartDate", table: "RecurringExpenses", columns: new[] { "UserId", "StartDate" });
            migrationBuilder.CreateIndex(
                name: "IX_SkippedOccurrences_IncomeSourceId_OccurrenceDate", table: "SkippedOccurrences", columns: new[] { "IncomeSourceId", "OccurrenceDate" });
            migrationBuilder.CreateIndex(
                name: "IX_SkippedOccurrences_RecurringExpenseId_OccurrenceDate", table: "SkippedOccurrences", columns: new[] { "RecurringExpenseId", "OccurrenceDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_Accounts_AccountId", table: "Expenses", column: "AccountId",
                principalTable: "Accounts", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_RecurringExpenses_RecurringExpenseId", table: "Expenses", column: "RecurringExpenseId",
                principalTable: "RecurringExpenses", principalColumn: "Id", onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_IncomeSources_Accounts_DefaultAccountId", table: "IncomeSources", column: "DefaultAccountId",
                principalTable: "Accounts", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_Expenses_Accounts_AccountId", table: "Expenses");
            migrationBuilder.DropForeignKey(name: "FK_Expenses_RecurringExpenses_RecurringExpenseId", table: "Expenses");
            migrationBuilder.DropForeignKey(name: "FK_IncomeSources_Accounts_DefaultAccountId", table: "IncomeSources");

            migrationBuilder.DropIndex(name: "IX_Expenses_AccountId", table: "Expenses");
            migrationBuilder.DropIndex(name: "IX_Expenses_RecurringExpenseId_OccurrenceDate", table: "Expenses");
            migrationBuilder.DropIndex(name: "IX_IncomeSources_DefaultAccountId", table: "IncomeSources");

            // The old structure comes back.
            migrationBuilder.AddColumn<string>(name: "Type", table: "Expenses", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "OneTime");
            migrationBuilder.AddColumn<string>(name: "Frequency", table: "Expenses", type: "nvarchar(20)", maxLength: 20, nullable: true);
            migrationBuilder.AddColumn<DateOnly>(name: "EndDate", table: "Expenses", type: "date", nullable: true);
            migrationBuilder.AddColumn<bool>(name: "IsActive", table: "Expenses", type: "bit", nullable: false, defaultValue: true);

            migrationBuilder.CreateTable(
                name: "OneTimeIncomes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AmountInBase = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_OneTimeIncomes", x => x.Id));

            migrationBuilder.CreateIndex(name: "IX_OneTimeIncomes_UserId_Date", table: "OneTimeIncomes", columns: new[] { "UserId", "Date" });

            // Templates go back to being recurring expenses, their confirmed occurrences back to being implied.
            migrationBuilder.Sql($@"
                INSERT INTO Expenses (Name, Amount, Currency, AmountInBase, [Type], [Date], Frequency, EndDate, CategoryId, Notes, IsActive, CreatedAtUtc, UserId)
                SELECT t.Name, t.Amount, t.Currency, ROUND(t.Amount * {Rate("t.UserId", "t.Currency", Today)}, 2), 'Recurring', t.StartDate,
                       t.Frequency, t.EndDate, t.CategoryId, NULL, t.IsActive, t.CreatedAtUtc, t.UserId
                FROM RecurringExpenses t
                INNER JOIN UserSettings st ON st.UserId = t.UserId;

                DELETE FROM Expenses WHERE RecurringExpenseId IS NOT NULL;

                INSERT INTO OneTimeIncomes (Amount, AmountInBase, CreatedAtUtc, Currency, [Date], Description, UserId)
                SELECT i.Amount, i.AmountInBase, i.CreatedAtUtc, i.Currency, i.[Date], i.Description, i.UserId
                FROM Incomes i WHERE i.IncomeSourceId IS NULL;");

            migrationBuilder.DropTable(name: "SkippedOccurrences");
            migrationBuilder.DropTable(name: "Incomes");
            migrationBuilder.DropTable(name: "RecurringExpenses");

            migrationBuilder.DropColumn(name: "AutoConfirm", table: "IncomeSources");
            migrationBuilder.DropColumn(name: "DefaultAccountId", table: "IncomeSources");
            migrationBuilder.DropColumn(name: "AccountId", table: "Expenses");
            migrationBuilder.DropColumn(name: "ChargedAmount", table: "Expenses");
            migrationBuilder.DropColumn(name: "CreditCardBalanceId", table: "Expenses");
            migrationBuilder.DropColumn(name: "ExchangeRateUsed", table: "Expenses");
            migrationBuilder.DropColumn(name: "IsExtraordinary", table: "Expenses");
            migrationBuilder.DropColumn(name: "IsRefund", table: "Expenses");
            migrationBuilder.DropColumn(name: "OccurrenceDate", table: "Expenses");
            migrationBuilder.DropColumn(name: "PaymentMethod", table: "Expenses");
            migrationBuilder.DropColumn(name: "RecurringExpenseId", table: "Expenses");
        }
    }
}
