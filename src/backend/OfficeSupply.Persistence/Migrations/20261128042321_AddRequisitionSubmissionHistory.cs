using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128042321_AddRequisitionSubmissionHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ApprovalActions",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequisitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FromStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                ToStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApprovalActions", x => x.Id);
                table.CheckConstraint("CK_ApprovalActions_FromStatus", "[FromStatus] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'PendingApproval', N'Approved', N'Rejected', N'Returned', N'Cancelled', N'PartiallyFulfilled', N'Fulfilled')");
                table.CheckConstraint("CK_ApprovalActions_ToStatus", "[ToStatus] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'PendingApproval', N'Approved', N'Rejected', N'Returned', N'Cancelled', N'PartiallyFulfilled', N'Fulfilled')");
                table.ForeignKey(
                    name: "FK_ApprovalActions_Requisitions_RequisitionId",
                    column: x => x.RequisitionId,
                    principalSchema: "procurement",
                    principalTable: "Requisitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ApprovalActions_Users_ActorId",
                    column: x => x.ActorId,
                    principalSchema: "identity",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ApprovalActions_ActorId",
            schema: "procurement",
            table: "ApprovalActions",
            column: "ActorId");

        migrationBuilder.CreateIndex(
            name: "IX_ApprovalActions_RequisitionId_OccurredAt_Id",
            schema: "procurement",
            table: "ApprovalActions",
            columns: new[] { "RequisitionId", "OccurredAt", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ApprovalActions",
            schema: "procurement");
    }
}
