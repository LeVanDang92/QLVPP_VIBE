using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128012259_AddUserWarehouseAssignments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UserWarehouseAssignments",
            schema: "identity",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserWarehouseAssignments", x => new { x.UserId, x.WarehouseId });
                table.ForeignKey(
                    name: "FK_UserWarehouseAssignments_Users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UserWarehouseAssignments_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inventory",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UserWarehouseAssignments_WarehouseId",
            schema: "identity",
            table: "UserWarehouseAssignments",
            column: "WarehouseId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UserWarehouseAssignments",
            schema: "identity");
    }
}
