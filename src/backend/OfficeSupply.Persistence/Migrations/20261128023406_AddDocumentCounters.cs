using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128023406_AddDocumentCounters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DocumentCounters",
            schema: "system",
            columns: table => new
            {
                DocumentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Period = table.Column<string>(type: "char(6)", nullable: false),
                LastNumber = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentCounters", x => new { x.DocumentType, x.Period });
                table.CheckConstraint("CK_DocumentCounters_LastNumber", "[LastNumber] >= 1");
                table.CheckConstraint("CK_DocumentCounters_Period", "[Period] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND TRY_CONVERT(date, [Period] + '01', 112) IS NOT NULL");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DocumentCounters",
            schema: "system");
    }
}
