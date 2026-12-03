using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202014004_AddPurchaseAllocations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PurchaseAllocations",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PurchaseOrderItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequisitionItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                ReceivedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                CancelledQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseAllocations", x => x.Id);
                table.CheckConstraint("CK_PurchaseAllocations_Quantities", "[Quantity] > 0 AND [ReceivedQuantity] >= 0 AND [CancelledQuantity] >= 0 AND [ReceivedQuantity] + [CancelledQuantity] <= [Quantity]");
                table.ForeignKey(
                    name: "FK_PurchaseAllocations_PurchaseOrderItems_PurchaseOrderItemId",
                    column: x => x.PurchaseOrderItemId,
                    principalSchema: "procurement",
                    principalTable: "PurchaseOrderItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseAllocations_RequisitionItems_RequisitionItemId",
                    column: x => x.RequisitionItemId,
                    principalSchema: "procurement",
                    principalTable: "RequisitionItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseAllocations_PurchaseOrderItemId_RequisitionItemId",
            schema: "procurement",
            table: "PurchaseAllocations",
            columns: new[] { "PurchaseOrderItemId", "RequisitionItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseAllocations_RequisitionItemId_PurchaseOrderItemId",
            schema: "procurement",
            table: "PurchaseAllocations",
            columns: new[] { "RequisitionItemId", "PurchaseOrderItemId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PurchaseAllocations",
            schema: "procurement");
    }
}
