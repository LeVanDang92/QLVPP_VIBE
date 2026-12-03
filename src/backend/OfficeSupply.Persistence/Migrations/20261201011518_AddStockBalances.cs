using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201011518_AddStockBalances : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StockBalances",
            schema: "inventory",
            columns: table => new
            {
                WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OnHand = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                Reserved = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockBalances", x => new { x.WarehouseId, x.ProductId });
                table.CheckConstraint("CK_StockBalances_Quantities", "[OnHand] >= [Reserved] AND [Reserved] >= 0");
                table.ForeignKey(
                    name: "FK_StockBalances_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockBalances_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inventory",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StockBalances_ProductId",
            schema: "inventory",
            table: "StockBalances",
            column: "ProductId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "StockBalances",
            schema: "inventory");
    }
}
