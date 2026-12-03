using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128030842_AddOrderCycles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "procurement");

        migrationBuilder.CreateTable(
            name: "OrderCycles",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                DeadlineAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                ReopenedReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderCycles", x => x.Id);
                table.CheckConstraint("CK_OrderCycles_Code", "DATALENGTH([Code]) = 14 AND [Code] COLLATE Latin1_General_100_BIN2 LIKE N'[0-9][0-9][0-9][0-9]-[0-9][0-9]'\nAND TRY_CONVERT(date, [Code] + N'-01', 23) IS NOT NULL");
                table.CheckConstraint("CK_OrderCycles_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Open', N'Closed')");
            });

        migrationBuilder.CreateIndex(
            name: "UX_OrderCycles_Code",
            schema: "procurement",
            table: "OrderCycles",
            column: "Code",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrderCycles",
            schema: "procurement");
    }
}
