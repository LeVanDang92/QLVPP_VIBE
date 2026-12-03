using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128025008_AddOutboxMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "notification");

        migrationBuilder.CreateTable(
            name: "OutboxMessages",
            schema: "notification",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EventKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Type = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Attempts = table.Column<int>(type: "int", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                LeaseUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                table.CheckConstraint("CK_OutboxMessages_Attempts", "[Attempts] >= 0");
                table.CheckConstraint("CK_OutboxMessages_Payload", "ISJSON([Payload]) = 1");
                table.CheckConstraint("CK_OutboxMessages_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Pending', N'Processing', N'Sent', N'DeadLetter')");
            });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessages_Status_NextAttemptAt",
            schema: "notification",
            table: "OutboxMessages",
            columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "UX_OutboxMessages_EventKey",
            schema: "notification",
            table: "OutboxMessages",
            column: "EventKey",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OutboxMessages",
            schema: "notification");
    }
}
