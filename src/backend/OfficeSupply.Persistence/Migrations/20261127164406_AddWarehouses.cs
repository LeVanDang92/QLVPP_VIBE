using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127164406_AddWarehouses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "inventory");

        migrationBuilder.CreateTable(
            name: "Warehouses",
            schema: "inventory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Warehouses", x => x.Id);
                table.ForeignKey(
                    name: "FK_Warehouses_Departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalSchema: "organization",
                    principalTable: "Departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Warehouses_DepartmentId",
            schema: "inventory",
            table: "Warehouses",
            column: "DepartmentId");

        migrationBuilder.CreateIndex(
            name: "UX_Warehouses_ActiveCentral",
            schema: "inventory",
            table: "Warehouses",
            column: "IsActive",
            unique: true,
            filter: "[IsActive] = 1 AND [DepartmentId] IS NULL");

        migrationBuilder.CreateIndex(
            name: "UX_Warehouses_ActiveDepartment",
            schema: "inventory",
            table: "Warehouses",
            column: "DepartmentId",
            unique: true,
            filter: "[IsActive] = 1 AND [DepartmentId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_Warehouses_Code",
            schema: "inventory",
            table: "Warehouses",
            column: "Code",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Warehouses",
            schema: "inventory");
    }
}
