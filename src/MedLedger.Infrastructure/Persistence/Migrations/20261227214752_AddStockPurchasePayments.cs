using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MedLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockPurchasePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "paid_at",
                table: "stock_transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_mode",
                table: "stock_transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_status",
                table: "stock_transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "supplier_name",
                table: "stock_transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "supplier_phone",
                table: "stock_transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "total_cost",
                table: "stock_transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_stx_cost_nonneg",
                table: "stock_transactions",
                sql: "total_cost IS NULL OR total_cost >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "chk_stx_payment_status",
                table: "stock_transactions",
                sql: "payment_status IS NULL OR payment_status IN ('PAID', 'UNPAID')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_stx_cost_nonneg",
                table: "stock_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "chk_stx_payment_status",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "paid_at",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "payment_mode",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "payment_status",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "supplier_name",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "supplier_phone",
                table: "stock_transactions");

            migrationBuilder.DropColumn(
                name: "total_cost",
                table: "stock_transactions");
        }
    }
}
