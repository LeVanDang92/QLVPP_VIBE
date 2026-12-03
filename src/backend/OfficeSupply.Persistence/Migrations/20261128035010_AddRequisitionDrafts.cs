using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128035010_AddRequisitionDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Requisitions",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                CycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequestedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AssignedApproverId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Requisitions", x => x.Id);
                table.CheckConstraint("CK_Requisitions_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'PendingApproval', N'Approved', N'Rejected', N'Returned', N'Cancelled', N'PartiallyFulfilled', N'Fulfilled')");
                table.ForeignKey(
                    name: "FK_Requisitions_Departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalSchema: "organization",
                    principalTable: "Departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Requisitions_OrderCycles_CycleId",
                    column: x => x.CycleId,
                    principalSchema: "procurement",
                    principalTable: "OrderCycles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Requisitions_Users_AssignedApproverId",
                    column: x => x.AssignedApproverId,
                    principalSchema: "identity",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Requisitions_Users_RequestedBy",
                    column: x => x.RequestedBy,
                    principalSchema: "identity",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RequisitionItems",
            schema: "procurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequisitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UnitOfMeasureId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequisitionItems", x => x.Id);
                table.CheckConstraint("CK_RequisitionItems_Quantity", "[Quantity] > 0");
                table.ForeignKey(
                    name: "FK_RequisitionItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "catalog",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RequisitionItems_Requisitions_RequisitionId",
                    column: x => x.RequisitionId,
                    principalSchema: "procurement",
                    principalTable: "Requisitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RequisitionItems_UnitsOfMeasure_UnitOfMeasureId",
                    column: x => x.UnitOfMeasureId,
                    principalSchema: "catalog",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RequisitionItems_ProductId",
            schema: "procurement",
            table: "RequisitionItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_RequisitionItems_UnitOfMeasureId",
            schema: "procurement",
            table: "RequisitionItems",
            column: "UnitOfMeasureId");

        migrationBuilder.CreateIndex(
            name: "UX_RequisitionItems_RequisitionProduct",
            schema: "procurement",
            table: "RequisitionItems",
            columns: new[] { "RequisitionId", "ProductId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Requisitions_AssignedApproverId",
            schema: "procurement",
            table: "Requisitions",
            column: "AssignedApproverId");

        migrationBuilder.CreateIndex(
            name: "IX_Requisitions_DepartmentId_CycleId_Status",
            schema: "procurement",
            table: "Requisitions",
            columns: new[] { "DepartmentId", "CycleId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Requisitions_RequestedBy",
            schema: "procurement",
            table: "Requisitions",
            column: "RequestedBy");

        migrationBuilder.CreateIndex(
            name: "UX_Requisitions_ActiveCycleDepartment",
            schema: "procurement",
            table: "Requisitions",
            columns: new[] { "CycleId", "DepartmentId" },
            unique: true,
            filter: "[Status] <> N'Cancelled' AND [Status] <> N'Rejected'");

        migrationBuilder.CreateIndex(
            name: "UX_Requisitions_Number",
            schema: "procurement",
            table: "Requisitions",
            column: "Number",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RequisitionItems",
            schema: "procurement");

        migrationBuilder.DropTable(
            name: "Requisitions",
            schema: "procurement");
    }
}
