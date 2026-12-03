using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201162220_AddSupplierProductPrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SupplierProductPrices",
            schema: "supplier",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                QuotationItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UnitPrice = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                Currency = table.Column<string>(type: "char(3)", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierProductPrices", x => x.Id);
                table.CheckConstraint("CK_SupplierProductPrices_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'");
                table.CheckConstraint("CK_SupplierProductPrices_Period", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
                table.CheckConstraint("CK_SupplierProductPrices_UnitPrice", "[UnitPrice] > 0");
                table.ForeignKey(
                    name: "FK_SupplierProductPrices_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupplierProductPrices_QuotationItems_QuotationItemId",
                    column: x => x.QuotationItemId,
                    principalSchema: "supplier",
                    principalTable: "QuotationItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupplierProductPrices_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "supplier",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SupplierProductPrices_ProductId",
            schema: "supplier",
            table: "SupplierProductPrices",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierProductPrices_QuotationItemId",
            schema: "supplier",
            table: "SupplierProductPrices",
            column: "QuotationItemId");

        migrationBuilder.CreateIndex(
            name: "UX_SupplierProductPrices_KeyDate",
            schema: "supplier",
            table: "SupplierProductPrices",
            columns: new[] { "SupplierId", "ProductId", "Currency", "EffectiveFrom" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SupplierProductPrices",
            schema: "supplier");
    }
}
