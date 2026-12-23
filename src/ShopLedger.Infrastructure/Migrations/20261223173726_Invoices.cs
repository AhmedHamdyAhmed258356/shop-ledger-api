using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShopLedger.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Invoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "Products",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "ShopCounters",
                columns: table => new
                {
                    ShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    NextInvoiceNumber = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopCounters", x => x.ShopId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ReferenceType_ReferenceId_ProductId_Reason",
                table: "StockMovements",
                columns: new[] { "ReferenceType", "ReferenceId", "ProductId", "Reason" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ShopId_CustomerId",
                table: "Invoices",
                columns: new[] { "ShopId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ShopId_IssuedAt",
                table: "Invoices",
                columns: new[] { "ShopId", "IssuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ShopId_Status",
                table: "Invoices",
                columns: new[] { "ShopId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShopCounters");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ReferenceType_ReferenceId_ProductId_Reason",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_ShopId_CustomerId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_ShopId_IssuedAt",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_ShopId_Status",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "Products");
        }
    }
}
