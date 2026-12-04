using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIncomePayDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FirstPayDay",
                table: "IncomeSourceRevisions",
                type: "int",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<int>(
                name: "SecondPayDay",
                table: "IncomeSourceRevisions",
                type: "int",
                nullable: false,
                defaultValue: 30);

            // Quincenal amounts were one payment; now they are the month. Withheld sources already typed the month.
            migrationBuilder.Sql(
                "UPDATE [IncomeSourceRevisions] SET [Amount] = [Amount] * 2 " +
                "WHERE [Frequency] = N'Biweekly' AND [AppliesSocialSecurity] = 0 AND [AppliesIncomeTax] = 0 AND [OtherDeductionsMonthly] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstPayDay",
                table: "IncomeSourceRevisions");

            migrationBuilder.DropColumn(
                name: "SecondPayDay",
                table: "IncomeSourceRevisions");
        }
    }
}
