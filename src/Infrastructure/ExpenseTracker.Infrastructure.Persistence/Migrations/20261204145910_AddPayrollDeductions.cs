using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollDeductions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ref");

            migrationBuilder.AddColumn<decimal>(
                name: "Deductions",
                table: "MonthCloses",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "GrossIncome",
                table: "MonthCloses",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "AppliesIncomeTax",
                table: "IncomeSourceRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AppliesSocialSecurity",
                table: "IncomeSourceRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "OtherDeductionsMonthly",
                table: "IncomeSourceRevisions",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "AfpAmount",
                table: "Incomes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DeductionMode",
                table: "Incomes",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "NetEntered");

            migrationBuilder.AddColumn<decimal>(
                name: "GrossAmount",
                table: "Incomes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "IsrAmount",
                table: "Incomes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OtherDeductions",
                table: "Incomes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SfsAmount",
                table: "Incomes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "IncomeTaxBrackets",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    FromAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ToAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Rate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    FixedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LegalReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, defaultValueSql: "SUSER_SNAME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomeTaxBrackets", x => x.Id);
                    table.CheckConstraint("CK_IncomeTaxBrackets_Range", "[ToAmount] IS NULL OR [ToAmount] > [FromAmount]");
                    table.CheckConstraint("CK_IncomeTaxBrackets_Rate", "[Rate] >= 0 AND [Rate] < 1");
                });

            migrationBuilder.CreateTable(
                name: "PayrollDeductionRates",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    EmployeeRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    MonthlySalaryCap = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    LegalReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, defaultValueSql: "SUSER_SNAME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollDeductionRates", x => x.Id);
                    table.CheckConstraint("CK_PayrollDeductionRates_Cap", "[MonthlySalaryCap] > 0");
                    table.CheckConstraint("CK_PayrollDeductionRates_Rate", "[EmployeeRate] >= 0 AND [EmployeeRate] < 1");
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "IncomeTaxBrackets",
                columns: new[] { "Id", "EffectiveFrom", "FixedAmount", "FromAmount", "LegalReference", "Order", "Rate", "ToAmount" },
                values: new object[,]
                {
                    { 1, new DateOnly(2026, 1, 1), 0m, 0m, "DGII DDG-AR1-2026-00001", 1, 0m, 416220m },
                    { 2, new DateOnly(2026, 1, 1), 0m, 416220m, "DGII DDG-AR1-2026-00001", 2, 0.15m, 624329m },
                    { 3, new DateOnly(2026, 1, 1), 31216m, 624329m, "DGII DDG-AR1-2026-00001", 3, 0.20m, 867123m },
                    { 4, new DateOnly(2026, 1, 1), 79776m, 867123m, "DGII DDG-AR1-2026-00001", 4, 0.25m, null },
                    { 5, new DateOnly(2027, 1, 1), 0m, 0m, "Ley 30-26 — verificar resolución DGII", 1, 0m, 480000m },
                    { 6, new DateOnly(2027, 1, 1), 0m, 480000m, "Ley 30-26 — verificar resolución DGII", 2, 0.15m, 685000m },
                    { 7, new DateOnly(2027, 1, 1), 30750m, 685000m, "Ley 30-26 — verificar resolución DGII", 3, 0.20m, 910000m },
                    { 8, new DateOnly(2027, 1, 1), 75750m, 910000m, "Ley 30-26 — verificar resolución DGII", 4, 0.25m, 4800000m },
                    { 9, new DateOnly(2027, 1, 1), 1048250m, 4800000m, "Ley 30-26 — verificar resolución DGII", 5, 0.27m, null }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "PayrollDeductionRates",
                columns: new[] { "Id", "Code", "EffectiveFrom", "EmployeeRate", "LegalReference", "MonthlySalaryCap" },
                values: new object[,]
                {
                    { 1, "SFS", new DateOnly(2026, 2, 1), 0.0304m, "Resolución TSS 01-2025", 232230m },
                    { 2, "AFP", new DateOnly(2026, 2, 1), 0.0287m, "Resolución TSS 01-2025", 464460m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncomeTaxBrackets_EffectiveFrom_Order",
                schema: "ref",
                table: "IncomeTaxBrackets",
                columns: new[] { "EffectiveFrom", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollDeductionRates_Code_EffectiveFrom",
                schema: "ref",
                table: "PayrollDeductionRates",
                columns: new[] { "Code", "EffectiveFrom" },
                unique: true);

            // What was already recorded is what arrived: it is its own gross, so no month changes.
            migrationBuilder.Sql("UPDATE Incomes SET GrossAmount = Amount");
            migrationBuilder.Sql("UPDATE MonthCloses SET GrossIncome = Income");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncomeTaxBrackets",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "PayrollDeductionRates",
                schema: "ref");

            migrationBuilder.DropColumn(
                name: "Deductions",
                table: "MonthCloses");

            migrationBuilder.DropColumn(
                name: "GrossIncome",
                table: "MonthCloses");

            migrationBuilder.DropColumn(
                name: "AppliesIncomeTax",
                table: "IncomeSourceRevisions");

            migrationBuilder.DropColumn(
                name: "AppliesSocialSecurity",
                table: "IncomeSourceRevisions");

            migrationBuilder.DropColumn(
                name: "OtherDeductionsMonthly",
                table: "IncomeSourceRevisions");

            migrationBuilder.DropColumn(
                name: "AfpAmount",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "DeductionMode",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "GrossAmount",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "IsrAmount",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "OtherDeductions",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "SfsAmount",
                table: "Incomes");
        }
    }
}
