using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkGoalsToSavings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Goals_Categories_CategoryId",
                table: "Goals");

            migrationBuilder.DropIndex(
                name: "IX_Goals_CategoryId",
                table: "Goals");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Goals");

            migrationBuilder.AddColumn<string>(
                name: "TrackingMode",
                table: "Goals",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "MonthlySavings");

            migrationBuilder.CreateTable(
                name: "GoalAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GoalId = table.Column<int>(type: "int", nullable: false),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalAccounts_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GoalAccounts_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GoalAccounts_AccountId",
                table: "GoalAccounts",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalAccounts_GoalId_AccountId",
                table: "GoalAccounts",
                columns: new[] { "GoalId", "AccountId" },
                unique: true);

            // Existing goals: with savings accounts they measure those balances (all of them linked);
            // without any they keep the default, the savings of each month.
            migrationBuilder.Sql(@"
                INSERT INTO GoalAccounts (GoalId, AccountId, UserId, CreatedAtUtc)
                SELECT g.Id, a.Id, g.UserId, SYSUTCDATETIME()
                FROM Goals g
                JOIN Accounts a ON a.UserId = g.UserId AND a.Purpose = 'Savings' AND a.IsActive = 1;

                UPDATE Goals SET TrackingMode = 'AccountBalance'
                WHERE Id IN (SELECT GoalId FROM GoalAccounts);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GoalAccounts");

            migrationBuilder.DropColumn(
                name: "TrackingMode",
                table: "Goals");

            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Goals",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Goals_CategoryId",
                table: "Goals",
                column: "CategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Goals_Categories_CategoryId",
                table: "Goals",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
