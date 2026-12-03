using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201061816_AddStockReservations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StockReservations",
            schema: "inventory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequisitionItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                ConsumedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                ReleasedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockReservations", x => x.Id);
                table.CheckConstraint("CK_StockReservations_Quantities", "[Quantity] > 0 AND [ConsumedQuantity] >= 0 AND [ReleasedQuantity] >= 0\nAND [ConsumedQuantity] + [ReleasedQuantity] <= [Quantity]");
                table.ForeignKey(
                    name: "FK_StockReservations_RequisitionItems_RequisitionItemId",
                    column: x => x.RequisitionItemId,
                    principalSchema: "procurement",
                    principalTable: "RequisitionItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReservations_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inventory",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StockReservations_RequisitionItemId_WarehouseId",
            schema: "inventory",
            table: "StockReservations",
            columns: new[] { "RequisitionItemId", "WarehouseId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockReservations_WarehouseId_RequisitionItemId",
            schema: "inventory",
            table: "StockReservations",
            columns: new[] { "WarehouseId", "RequisitionItemId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "StockReservations",
            schema: "inventory");
    }
}
