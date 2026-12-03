using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127065905_AddDefaultPermissionCatalog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Permissions",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Permissions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RolePermissions",
            schema: "identity",
            columns: table => new
            {
                RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PermissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Scope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionId, x.Scope });
                table.CheckConstraint("CK_RolePermissions_Scope", "[Scope] IN ('Own', 'Department', 'Assigned', 'All')");
                table.ForeignKey(
                    name: "FK_RolePermissions_Permissions_PermissionId",
                    column: x => x.PermissionId,
                    principalSchema: "identity",
                    principalTable: "Permissions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RolePermissions_Roles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "identity",
                    principalTable: "Roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "UX_Permissions_Key",
            schema: "identity",
            table: "Permissions",
            column: "Key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RolePermissions_PermissionId",
            schema: "identity",
            table: "RolePermissions",
            column: "PermissionId");

        migrationBuilder.Sql("""
            DECLARE @createdAt datetimeoffset = '2026-11-27T00:00:00+00:00';

            INSERT INTO [identity].[Roles] ([Id], [Name], [NormalizedName], [CreatedAt])
            SELECT seed.[Id], seed.[Name], seed.[NormalizedName], @createdAt
            FROM (VALUES
            (N'01a21a4d-4000-74a1-8adc-270000000001', N'SystemAdmin', N'SYSTEMADMIN'),
            (N'01a21a4d-4000-74a1-8adc-270000000002', N'DepartmentStaff', N'DEPARTMENTSTAFF'),
            (N'01a21a4d-4000-74a1-8adc-270000000003', N'DepartmentManager', N'DEPARTMENTMANAGER'),
            (N'01a21a4d-4000-74a1-8adc-270000000004', N'PurchasingStaff', N'PURCHASINGSTAFF'),
            (N'01a21a4d-4000-74a1-8adc-270000000005', N'WarehouseStaff', N'WAREHOUSESTAFF'),
            (N'01a21a4d-4000-74a1-8adc-270000000006', N'WarehouseManager', N'WAREHOUSEMANAGER'),
            (N'01a21a4d-4000-74a1-8adc-270000000007', N'Accountant', N'ACCOUNTANT'),
            (N'01a21a4d-4000-74a1-8adc-270000000008', N'Management', N'MANAGEMENT')
            ) AS seed ([Id], [Name], [NormalizedName])
            WHERE NOT EXISTS (
                SELECT 1 FROM [identity].[Roles] AS existing WITH (UPDLOCK, HOLDLOCK)
                WHERE existing.[NormalizedName] = seed.[NormalizedName]
            );

            INSERT INTO [identity].[Permissions] ([Id], [Key], [Description], [CreatedAt])
            SELECT seed.[Id], seed.[Key], seed.[Description], @createdAt
            FROM (VALUES
            (N'01a21a4d-4000-74a2-8adc-270000000001', N'identity.manage', N'Manage users, roles and permissions'),
            (N'01a21a4d-4000-74a2-8adc-270000000002', N'organization.manage', N'Manage departments and employees'),
            (N'01a21a4d-4000-74a2-8adc-270000000003', N'audit.view', N'View audit logs'),
            (N'01a21a4d-4000-74a2-8adc-270000000004', N'catalog.view', N'View catalog'),
            (N'01a21a4d-4000-74a2-8adc-270000000005', N'suppliers.view', N'View suppliers'),
            (N'01a21a4d-4000-74a2-8adc-270000000006', N'catalog.manage', N'Manage catalog'),
            (N'01a21a4d-4000-74a2-8adc-270000000007', N'suppliers.manage', N'Manage suppliers'),
            (N'01a21a4d-4000-74a2-8adc-270000000008', N'prices.view', N'View supplier prices'),
            (N'01a21a4d-4000-74a2-8adc-270000000009', N'prices.manage', N'Manage supplier prices'),
            (N'01a21a4d-4000-74a2-8adc-27000000000a', N'cycles.manage', N'Manage order cycles'),
            (N'01a21a4d-4000-74a2-8adc-27000000000b', N'requisitions.consolidate', N'Consolidate requisitions'),
            (N'01a21a4d-4000-74a2-8adc-27000000000c', N'cycles.view', N'View order cycles'),
            (N'01a21a4d-4000-74a2-8adc-27000000000d', N'requisitions.create', N'Create requisitions'),
            (N'01a21a4d-4000-74a2-8adc-27000000000e', N'requisitions.edit', N'Edit requisitions'),
            (N'01a21a4d-4000-74a2-8adc-27000000000f', N'requisitions.submit', N'Submit requisitions'),
            (N'01a21a4d-4000-74a2-8adc-270000000010', N'requisitions.cancel', N'Cancel requisitions'),
            (N'01a21a4d-4000-74a2-8adc-270000000011', N'requisitions.view', N'View requisitions'),
            (N'01a21a4d-4000-74a2-8adc-270000000012', N'requisitions.approve', N'Approve, reject or return requisitions'),
            (N'01a21a4d-4000-74a2-8adc-270000000013', N'quotations.manage', N'Manage quotations'),
            (N'01a21a4d-4000-74a2-8adc-270000000014', N'purchase-orders.manage', N'Manage purchase orders'),
            (N'01a21a4d-4000-74a2-8adc-270000000015', N'purchase-orders.view', N'View purchase orders'),
            (N'01a21a4d-4000-74a2-8adc-270000000016', N'inventory.view', N'View inventory'),
            (N'01a21a4d-4000-74a2-8adc-270000000017', N'inventory.receive', N'Receive stock'),
            (N'01a21a4d-4000-74a2-8adc-270000000018', N'inventory.transfer', N'Transfer stock'),
            (N'01a21a4d-4000-74a2-8adc-270000000019', N'inventory.issue', N'Issue stock'),
            (N'01a21a4d-4000-74a2-8adc-27000000001a', N'inventory.stocktake', N'Record stocktakes'),
            (N'01a21a4d-4000-74a2-8adc-27000000001b', N'inventory.reverse', N'Reverse stock postings'),
            (N'01a21a4d-4000-74a2-8adc-27000000001c', N'inventory.stocktake.approve', N'Approve stocktakes'),
            (N'01a21a4d-4000-74a2-8adc-27000000001d', N'finance.view', N'View finance records'),
            (N'01a21a4d-4000-74a2-8adc-27000000001e', N'finance.manage', N'Manage finance records'),
            (N'01a21a4d-4000-74a2-8adc-27000000001f', N'reports.view', N'View reports'),
            (N'01a21a4d-4000-74a2-8adc-270000000020', N'reports.export', N'Export reports'),
            (N'01a21a4d-4000-74a2-8adc-270000000021', N'notifications.view', N'View notifications'),
            (N'01a21a4d-4000-74a2-8adc-270000000022', N'notifications.read', N'Mark notifications as read'),
            (N'01a21a4d-4000-74a2-8adc-270000000023', N'profile.manage', N'Manage own profile')
            ) AS seed ([Id], [Key], [Description])
            WHERE NOT EXISTS (
                SELECT 1 FROM [identity].[Permissions] AS existing WITH (UPDLOCK, HOLDLOCK)
                WHERE existing.[Key] = seed.[Key]
            );

            INSERT INTO [identity].[RolePermissions] ([RoleId], [PermissionId], [Scope])
            SELECT role.[Id], permission.[Id], seed.[Scope]
            FROM (VALUES
            (N'SYSTEMADMIN', N'identity.manage', N'All'),
            (N'SYSTEMADMIN', N'organization.manage', N'All'),
            (N'SYSTEMADMIN', N'audit.view', N'All'),
            (N'DEPARTMENTSTAFF', N'catalog.view', N'All'),
            (N'DEPARTMENTSTAFF', N'suppliers.view', N'All'),
            (N'DEPARTMENTSTAFF', N'cycles.view', N'All'),
            (N'DEPARTMENTMANAGER', N'catalog.view', N'All'),
            (N'DEPARTMENTMANAGER', N'suppliers.view', N'All'),
            (N'DEPARTMENTMANAGER', N'cycles.view', N'All'),
            (N'PURCHASINGSTAFF', N'catalog.view', N'All'),
            (N'PURCHASINGSTAFF', N'suppliers.view', N'All'),
            (N'PURCHASINGSTAFF', N'cycles.view', N'All'),
            (N'WAREHOUSESTAFF', N'catalog.view', N'All'),
            (N'WAREHOUSESTAFF', N'suppliers.view', N'All'),
            (N'WAREHOUSESTAFF', N'cycles.view', N'All'),
            (N'WAREHOUSEMANAGER', N'catalog.view', N'All'),
            (N'WAREHOUSEMANAGER', N'suppliers.view', N'All'),
            (N'WAREHOUSEMANAGER', N'cycles.view', N'All'),
            (N'ACCOUNTANT', N'catalog.view', N'All'),
            (N'ACCOUNTANT', N'suppliers.view', N'All'),
            (N'ACCOUNTANT', N'cycles.view', N'All'),
            (N'MANAGEMENT', N'catalog.view', N'All'),
            (N'MANAGEMENT', N'suppliers.view', N'All'),
            (N'MANAGEMENT', N'cycles.view', N'All'),
            (N'PURCHASINGSTAFF', N'catalog.manage', N'All'),
            (N'PURCHASINGSTAFF', N'suppliers.manage', N'All'),
            (N'PURCHASINGSTAFF', N'prices.view', N'All'),
            (N'PURCHASINGSTAFF', N'prices.manage', N'All'),
            (N'PURCHASINGSTAFF', N'cycles.manage', N'All'),
            (N'PURCHASINGSTAFF', N'requisitions.consolidate', N'All'),
            (N'PURCHASINGSTAFF', N'quotations.manage', N'All'),
            (N'PURCHASINGSTAFF', N'purchase-orders.manage', N'All'),
            (N'ACCOUNTANT', N'prices.view', N'All'),
            (N'MANAGEMENT', N'prices.view', N'All'),
            (N'DEPARTMENTSTAFF', N'requisitions.create', N'Own'),
            (N'DEPARTMENTSTAFF', N'requisitions.edit', N'Own'),
            (N'DEPARTMENTSTAFF', N'requisitions.submit', N'Own'),
            (N'DEPARTMENTSTAFF', N'requisitions.cancel', N'Own'),
            (N'DEPARTMENTMANAGER', N'requisitions.create', N'Own'),
            (N'DEPARTMENTMANAGER', N'requisitions.edit', N'Own'),
            (N'DEPARTMENTMANAGER', N'requisitions.submit', N'Own'),
            (N'DEPARTMENTMANAGER', N'requisitions.cancel', N'Own'),
            (N'DEPARTMENTSTAFF', N'requisitions.view', N'Own'),
            (N'DEPARTMENTMANAGER', N'requisitions.view', N'Department'),
            (N'DEPARTMENTMANAGER', N'reports.view', N'Department'),
            (N'DEPARTMENTMANAGER', N'reports.export', N'Department'),
            (N'PURCHASINGSTAFF', N'requisitions.view', N'All'),
            (N'PURCHASINGSTAFF', N'inventory.view', N'All'),
            (N'MANAGEMENT', N'requisitions.view', N'All'),
            (N'MANAGEMENT', N'inventory.view', N'All'),
            (N'WAREHOUSESTAFF', N'requisitions.view', N'Assigned'),
            (N'WAREHOUSESTAFF', N'purchase-orders.view', N'Assigned'),
            (N'WAREHOUSESTAFF', N'inventory.receive', N'Assigned'),
            (N'WAREHOUSESTAFF', N'inventory.transfer', N'Assigned'),
            (N'WAREHOUSESTAFF', N'inventory.issue', N'Assigned'),
            (N'WAREHOUSESTAFF', N'inventory.stocktake', N'Assigned'),
            (N'DEPARTMENTMANAGER', N'requisitions.approve', N'Assigned'),
            (N'PURCHASINGSTAFF', N'purchase-orders.view', N'All'),
            (N'PURCHASINGSTAFF', N'reports.view', N'All'),
            (N'PURCHASINGSTAFF', N'reports.export', N'All'),
            (N'ACCOUNTANT', N'purchase-orders.view', N'All'),
            (N'ACCOUNTANT', N'reports.view', N'All'),
            (N'ACCOUNTANT', N'reports.export', N'All'),
            (N'MANAGEMENT', N'purchase-orders.view', N'All'),
            (N'MANAGEMENT', N'reports.view', N'All'),
            (N'MANAGEMENT', N'reports.export', N'All'),
            (N'WAREHOUSESTAFF', N'inventory.view', N'Assigned'),
            (N'WAREHOUSESTAFF', N'reports.view', N'Assigned'),
            (N'WAREHOUSESTAFF', N'reports.export', N'Assigned'),
            (N'WAREHOUSEMANAGER', N'inventory.view', N'Assigned'),
            (N'WAREHOUSEMANAGER', N'reports.view', N'Assigned'),
            (N'WAREHOUSEMANAGER', N'reports.export', N'Assigned'),
            (N'DEPARTMENTSTAFF', N'inventory.view', N'Department'),
            (N'DEPARTMENTMANAGER', N'inventory.view', N'Department'),
            (N'WAREHOUSEMANAGER', N'inventory.reverse', N'Assigned'),
            (N'WAREHOUSEMANAGER', N'inventory.stocktake.approve', N'Assigned'),
            (N'ACCOUNTANT', N'finance.view', N'All'),
            (N'ACCOUNTANT', N'finance.manage', N'All'),
            (N'MANAGEMENT', N'finance.view', N'All'),
            (N'SYSTEMADMIN', N'notifications.view', N'Own'),
            (N'SYSTEMADMIN', N'notifications.read', N'Own'),
            (N'SYSTEMADMIN', N'profile.manage', N'Own'),
            (N'DEPARTMENTSTAFF', N'notifications.view', N'Own'),
            (N'DEPARTMENTSTAFF', N'notifications.read', N'Own'),
            (N'DEPARTMENTSTAFF', N'profile.manage', N'Own'),
            (N'DEPARTMENTMANAGER', N'notifications.view', N'Own'),
            (N'DEPARTMENTMANAGER', N'notifications.read', N'Own'),
            (N'DEPARTMENTMANAGER', N'profile.manage', N'Own'),
            (N'PURCHASINGSTAFF', N'notifications.view', N'Own'),
            (N'PURCHASINGSTAFF', N'notifications.read', N'Own'),
            (N'PURCHASINGSTAFF', N'profile.manage', N'Own'),
            (N'WAREHOUSESTAFF', N'notifications.view', N'Own'),
            (N'WAREHOUSESTAFF', N'notifications.read', N'Own'),
            (N'WAREHOUSESTAFF', N'profile.manage', N'Own'),
            (N'WAREHOUSEMANAGER', N'notifications.view', N'Own'),
            (N'WAREHOUSEMANAGER', N'notifications.read', N'Own'),
            (N'WAREHOUSEMANAGER', N'profile.manage', N'Own'),
            (N'ACCOUNTANT', N'notifications.view', N'Own'),
            (N'ACCOUNTANT', N'notifications.read', N'Own'),
            (N'ACCOUNTANT', N'profile.manage', N'Own'),
            (N'MANAGEMENT', N'notifications.view', N'Own'),
            (N'MANAGEMENT', N'notifications.read', N'Own'),
            (N'MANAGEMENT', N'profile.manage', N'Own')
            ) AS seed ([RoleName], [PermissionKey], [Scope])
            JOIN [identity].[Roles] AS role ON role.[NormalizedName] = seed.[RoleName]
            JOIN [identity].[Permissions] AS permission ON permission.[Key] = seed.[PermissionKey]
            WHERE NOT EXISTS (
                SELECT 1 FROM [identity].[RolePermissions] AS existing WITH (UPDLOCK, HOLDLOCK)
                WHERE existing.[RoleId] = role.[Id] AND existing.[PermissionId] = permission.[Id] AND existing.[Scope] = seed.[Scope]
            );
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RolePermissions",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "Permissions",
            schema: "identity");
    }
}
