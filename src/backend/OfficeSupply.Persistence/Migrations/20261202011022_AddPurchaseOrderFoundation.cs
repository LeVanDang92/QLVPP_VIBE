using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202011022_AddPurchaseOrderFoundation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PurchaseOrders",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Currency = table.Column<string>(type: "char(3)", nullable: false),
                OrderedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                ExpectedDate = table.Column<DateOnly>(type: "date", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrders", x => x.Id);
                table.CheckConstraint("CK_PurchaseOrders_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 = 'VND'");
                table.CheckConstraint("CK_PurchaseOrders_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Confirmed', N'PartiallyReceived', N'Received', N'Closed', N'Cancelled')");
                table.ForeignKey(
                    name: "FK_PurchaseOrders_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "supplier",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseOrders_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inventory",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PurchaseOrderItems",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PurchaseOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                QuotationItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                PriceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrderItems", x => x.Id);
                table.CheckConstraint("CK_PurchaseOrderItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0");
                table.ForeignKey(
                    name: "FK_PurchaseOrderItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseOrderItems_PurchaseOrders_PurchaseOrderId",
                    column: x => x.PurchaseOrderId,
                    principalSchema: "procurement",
                    principalTable: "PurchaseOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseOrderItems_QuotationItems_QuotationItemId",
                    column: x => x.QuotationItemId,
                    principalSchema: "supplier",
                    principalTable: "QuotationItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseOrderItems_SupplierProductPrices_PriceId",
                    column: x => x.PriceId,
                    principalSchema: "supplier",
                    principalTable: "SupplierProductPrices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderItems_PriceId",
            schema: "procurement",
            table: "PurchaseOrderItems",
            column: "PriceId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderItems_ProductId",
            schema: "procurement",
            table: "PurchaseOrderItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderItems_PurchaseOrderId_ProductId",
            schema: "procurement",
            table: "PurchaseOrderItems",
            columns: new[] { "PurchaseOrderId", "ProductId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderItems_QuotationItemId",
            schema: "procurement",
            table: "PurchaseOrderItems",
            column: "QuotationItemId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_Number",
            schema: "procurement",
            table: "PurchaseOrders",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_SupplierId_Status",
            schema: "procurement",
            table: "PurchaseOrders",
            columns: new[] { "SupplierId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_WarehouseId",
            schema: "procurement",
            table: "PurchaseOrders",
            column: "WarehouseId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PurchaseOrderItems",
            schema: "procurement");

        migrationBuilder.DropTable(
            name: "PurchaseOrders",
            schema: "procurement");
    }
}
