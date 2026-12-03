using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201021918_AddStockMovements : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StockMovements",
            schema: "inventory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MovementType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                QuantityDelta = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SourceItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Leg = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                ReversesMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockMovements", x => x.Id);
                table.CheckConstraint("CK_StockMovements_Identifiers", "[SourceId] <> '00000000-0000-0000-0000-000000000000'\nAND [SourceItemId] <> '00000000-0000-0000-0000-000000000000'");
                table.CheckConstraint("CK_StockMovements_QuantityDelta", "[QuantityDelta] <> 0 AND (\n    ([MovementType] IN (N'Receipt', N'TransferIn') AND [QuantityDelta] > 0)\n    OR ([MovementType] IN (N'Issue', N'TransferOut') AND [QuantityDelta] < 0)\n    OR [MovementType] IN (N'StocktakeAdjustment', N'Reversal'))");
                table.CheckConstraint("CK_StockMovements_ReversalReference", "[ReversesMovementId] IS NULL OR [ReversesMovementId] <> [Id]");
                table.CheckConstraint("CK_StockMovements_Source", "([ReversesMovementId] IS NULL AND (\n    ([MovementType] = N'Receipt' AND [SourceType] = N'GoodsReceipt' AND [Leg] = N'Single')\n    OR ([MovementType] = N'Issue' AND [SourceType] = N'StockIssue' AND [Leg] = N'Single')\n    OR ([MovementType] = N'TransferOut' AND [SourceType] = N'StockTransfer' AND [Leg] = N'Source')\n    OR ([MovementType] = N'TransferIn' AND [SourceType] = N'StockTransfer' AND [Leg] = N'Destination')\n    OR ([MovementType] = N'StocktakeAdjustment' AND [SourceType] = N'Stocktake' AND [Leg] = N'Single')))\nOR ([ReversesMovementId] IS NOT NULL AND [MovementType] = N'Reversal' AND (\n    ([SourceType] = N'StockTransfer' AND [Leg] IN (N'ReverseSource', N'ReverseDestination'))\n    OR ([SourceType] IN (N'GoodsReceipt', N'StockIssue', N'Stocktake') AND [Leg] = N'ReverseSingle')))");
                table.CheckConstraint("CK_StockMovements_UtcTimestamps", "DATEPART(TZOFFSET, [OccurredAt]) = 0 AND DATEPART(TZOFFSET, [CreatedAt]) = 0");
                table.ForeignKey(
                    name: "FK_StockMovements_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockMovements_StockMovements_ReversesMovementId",
                    column: x => x.ReversesMovementId,
                    principalSchema: "inventory",
                    principalTable: "StockMovements",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockMovements_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inventory",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StockMovements_OccurredAt_WarehouseId",
            schema: "inventory",
            table: "StockMovements",
            columns: new[] { "OccurredAt", "WarehouseId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockMovements_ProductId",
            schema: "inventory",
            table: "StockMovements",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockMovements_WarehouseId_ProductId_OccurredAt_Id",
            schema: "inventory",
            table: "StockMovements",
            columns: new[] { "WarehouseId", "ProductId", "OccurredAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "UX_StockMovements_ReversesMovementId",
            schema: "inventory",
            table: "StockMovements",
            column: "ReversesMovementId",
            unique: true,
            filter: "[ReversesMovementId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_StockMovements_Source",
            schema: "inventory",
            table: "StockMovements",
            columns: new[] { "SourceType", "SourceItemId", "Leg" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "StockMovements",
            schema: "inventory");
    }
}
