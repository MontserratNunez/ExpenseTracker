using ExpenseTracker.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MigrateLegacyData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NeedsReview",
                table: "CreditCards",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsBalanceReview",
                table: "Accounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Accounts that an earlier phase created for the migrated history also start at zero.
            migrationBuilder.Sql("UPDATE Accounts SET NeedsBalanceReview = 1 WHERE Name = N'Cuenta principal (migrada)'");

            migrationBuilder.Sql(LegacyDataScript.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NeedsReview",
                table: "CreditCards");

            migrationBuilder.DropColumn(
                name: "NeedsBalanceReview",
                table: "Accounts");
        }
    }
}
