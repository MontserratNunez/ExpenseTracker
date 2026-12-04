using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDebtPaymentOrigin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FromAccountId",
                table: "DebtPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "DebtPayments",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Installment");

            migrationBuilder.AddColumn<decimal>(
                name: "OtherCharges",
                table: "DebtPayments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            // Debts are loans and mortgages now: a car loan or any other kind is a loan (credit cards will become cards).
            migrationBuilder.Sql(@"
                CREATE TABLE LegacyCardDebts (DebtId int NOT NULL PRIMARY KEY);
                EXEC('INSERT INTO LegacyCardDebts (DebtId) SELECT Id FROM Debts WHERE DebtType = ''CreditCard''');");
            migrationBuilder.Sql("UPDATE Debts SET DebtType = 'Loan' WHERE DebtType NOT IN ('Loan', 'Mortgage')");

            migrationBuilder.CreateIndex(
                name: "IX_DebtPayments_FromAccountId",
                table: "DebtPayments",
                column: "FromAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_DebtPayments_Accounts_FromAccountId",
                table: "DebtPayments",
                column: "FromAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DebtPayments_Accounts_FromAccountId",
                table: "DebtPayments");

            migrationBuilder.DropIndex(
                name: "IX_DebtPayments_FromAccountId",
                table: "DebtPayments");

            migrationBuilder.DropColumn(
                name: "FromAccountId",
                table: "DebtPayments");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "DebtPayments");

            migrationBuilder.DropColumn(
                name: "OtherCharges",
                table: "DebtPayments");
        }
    }
}
