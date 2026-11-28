using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FulfilDesk.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class OperationalDiagnosticsAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DurationMs",
                table: "RefreshAttempts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrdersChecked",
                table: "RefreshAttempts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshAttempts_AtUtc",
                table: "RefreshAttempts",
                column: "AtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_SourceStatus",
                table: "Orders",
                column: "SourceStatus");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_State",
                table: "Orders",
                column: "State");

            migrationBuilder.CreateIndex(
                name: "IX_Activities_Action",
                table: "Activities",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_Activities_AtUtc",
                table: "Activities",
                column: "AtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Activities_OrderId",
                table: "Activities",
                column: "OrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefreshAttempts_AtUtc",
                table: "RefreshAttempts");

            migrationBuilder.DropIndex(
                name: "IX_Orders_SourceStatus",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_State",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Activities_Action",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_AtUtc",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_OrderId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "DurationMs",
                table: "RefreshAttempts");

            migrationBuilder.DropColumn(
                name: "OrdersChecked",
                table: "RefreshAttempts");
        }
    }
}
