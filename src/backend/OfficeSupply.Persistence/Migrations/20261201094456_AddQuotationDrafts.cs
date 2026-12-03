using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201094456_AddQuotationDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Quotations",
            schema: "supplier",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                ValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
                Currency = table.Column<string>(type: "char(3)", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Quotations", x => x.Id);
                table.CheckConstraint("CK_Quotations_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'");
                table.CheckConstraint("CK_Quotations_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Submitted', N'Accepted', N'Rejected', N'Cancelled')");
                table.ForeignKey(
                    name: "FK_Quotations_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "supplier",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "QuotationItems",
            schema: "supplier",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                QuotationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UnitOfMeasureId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuotationItems", x => x.Id);
                table.CheckConstraint("CK_QuotationItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0");
                table.ForeignKey(
                    name: "FK_QuotationItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_QuotationItems_Quotations_QuotationId",
                    column: x => x.QuotationId,
                    principalSchema: "supplier",
                    principalTable: "Quotations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_QuotationItems_UnitsOfMeasure_UnitOfMeasureId",
                    column: x => x.UnitOfMeasureId,
                    principalSchema: "catalog",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_QuotationItems_ProductId",
            schema: "supplier",
            table: "QuotationItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_QuotationItems_QuotationId_ProductId",
            schema: "supplier",
            table: "QuotationItems",
            columns: new[] { "QuotationId", "ProductId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_QuotationItems_UnitOfMeasureId",
            schema: "supplier",
            table: "QuotationItems",
            column: "UnitOfMeasureId");

        migrationBuilder.CreateIndex(
            name: "IX_Quotations_CreatedAt_Id",
            schema: "supplier",
            table: "Quotations",
            columns: new[] { "CreatedAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Quotations_Number",
            schema: "supplier",
            table: "Quotations",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Quotations_SupplierId_Status",
            schema: "supplier",
            table: "Quotations",
            columns: new[] { "SupplierId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Quotations_ValidUntil_Id",
            schema: "supplier",
            table: "Quotations",
            columns: new[] { "ValidUntil", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "QuotationItems",
            schema: "supplier");

        migrationBuilder.DropTable(
            name: "Quotations",
            schema: "supplier");
    }
}
