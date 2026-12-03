using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfficeSupply.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127155629_SeedUnitsOfMeasure : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Begin approved unit seed
            INSERT INTO [catalog].[UnitsOfMeasure] ([Id], [Code], [Name], [IsActive], [CreatedAt])
            SELECT seed.Id, seed.Code, seed.Name, 1, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')
            FROM (VALUES
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000001'), N'PCS', N'Cái'),
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000002'), N'BOX', N'Hộp'),
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000003'), N'PACK', N'Gói'),
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000004'), N'SET', N'Bộ'),
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000005'), N'REAM', N'Ram'),
                (CONVERT(uniqueidentifier, '01a21db8-efc8-7e22-8000-000000000006'), N'ROLL', N'Cuộn')
            ) AS seed (Id, Code, Name)
            WHERE NOT EXISTS (
                SELECT 1 FROM [catalog].[UnitsOfMeasure] AS existing WITH (UPDLOCK, HOLDLOCK)
                WHERE existing.Code = seed.Code OR existing.Id = seed.Id
            );
            -- End approved unit seed
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve units that administrators may have customized or linked to products.
    }
}
