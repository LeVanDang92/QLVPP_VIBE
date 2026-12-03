using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

public partial class SeedCentralWarehouse : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Begin approved central seed
            DECLARE @LockResult int;
            EXEC @LockResult = sys.sp_getapplock @Resource = 'QLVPP.SeedCentralWarehouse',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @LockResult < 0
                THROW 51050, 'Could not acquire the central warehouse seed lock.', 1;

            IF EXISTS (
                SELECT 1 FROM [inventory].[Warehouses] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Code] = N'WH-CENTRAL' AND ([DepartmentId] IS NOT NULL OR [IsActive] = 0)
            )
                THROW 51051, 'The approved central warehouse code is already used by another warehouse or an inactive warehouse.', 1;

            IF NOT EXISTS (
                SELECT 1 FROM [inventory].[Warehouses] WITH (UPDLOCK, HOLDLOCK)
                WHERE [IsActive] = 1 AND [DepartmentId] IS NULL
            )
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM [inventory].[Warehouses] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = '019accbd-2b80-7a70-aad8-8643ad065a0e'
                )
                    THROW 51052, 'The approved central warehouse seed identifier is already in use.', 1;

                INSERT INTO [inventory].[Warehouses] ([Id], [Code], [Name], [IsActive], [CreatedAt])
                VALUES ('019accbd-2b80-7a70-aad8-8643ad065a0e', N'WH-CENTRAL', N'Kho trung tâm', 1, SYSDATETIMEOFFSET() AT TIME ZONE 'UTC');
            END;
            -- End approved central seed
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve warehouse identity and history even if this seed migration is reverted.
    }
}
