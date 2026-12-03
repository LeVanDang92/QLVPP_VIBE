using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("StockMovements", "inventory", table =>
        {
            table.HasCheckConstraint("CK_StockMovements_QuantityDelta", """
                [QuantityDelta] <> 0 AND (
                    ([MovementType] IN (N'Receipt', N'TransferIn') AND [QuantityDelta] > 0)
                    OR ([MovementType] IN (N'Issue', N'TransferOut') AND [QuantityDelta] < 0)
                    OR [MovementType] IN (N'StocktakeAdjustment', N'Reversal'))
                """);
            table.HasCheckConstraint("CK_StockMovements_Source", """
                ([ReversesMovementId] IS NULL AND (
                    ([MovementType] = N'Receipt' AND [SourceType] = N'GoodsReceipt' AND [Leg] = N'Single')
                    OR ([MovementType] = N'Issue' AND [SourceType] = N'StockIssue' AND [Leg] = N'Single')
                    OR ([MovementType] = N'TransferOut' AND [SourceType] = N'StockTransfer' AND [Leg] = N'Source')
                    OR ([MovementType] = N'TransferIn' AND [SourceType] = N'StockTransfer' AND [Leg] = N'Destination')
                    OR ([MovementType] = N'StocktakeAdjustment' AND [SourceType] = N'Stocktake' AND [Leg] = N'Single')))
                OR ([ReversesMovementId] IS NOT NULL AND [MovementType] = N'Reversal' AND (
                    ([SourceType] = N'StockTransfer' AND [Leg] IN (N'ReverseSource', N'ReverseDestination'))
                    OR ([SourceType] IN (N'GoodsReceipt', N'StockIssue', N'Stocktake') AND [Leg] = N'ReverseSingle')))
                """);
            table.HasCheckConstraint("CK_StockMovements_Identifiers", """
                [SourceId] <> '00000000-0000-0000-0000-000000000000'
                AND [SourceItemId] <> '00000000-0000-0000-0000-000000000000'
                """);
            table.HasCheckConstraint("CK_StockMovements_ReversalReference",
                "[ReversesMovementId] IS NULL OR [ReversesMovementId] <> [Id]");
            table.HasCheckConstraint("CK_StockMovements_UtcTimestamps",
                "DATEPART(TZOFFSET, [OccurredAt]) = 0 AND DATEPART(TZOFFSET, [CreatedAt]) = 0");
        });

        builder.HasKey(movement => movement.Id);
        builder.Property(movement => movement.Id).ValueGeneratedNever();
        builder.Property(movement => movement.MovementType).HasConversion<string>().HasMaxLength(32)
            .UseCollation("Latin1_General_100_BIN2");
        builder.Property(movement => movement.SourceType).HasConversion<string>().HasMaxLength(32)
            .UseCollation("Latin1_General_100_BIN2");
        builder.Property(movement => movement.Leg).HasConversion<string>().HasMaxLength(32)
            .UseCollation("Latin1_General_100_BIN2");
        builder.Property(movement => movement.QuantityDelta).HasPrecision(18, 3);
        builder.Property(movement => movement.OccurredAt).HasColumnType("datetimeoffset(7)");
        builder.Property(movement => movement.CreatedAt).HasColumnType("datetimeoffset(7)");

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(movement => movement.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(movement => movement.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockMovement>().WithMany().HasForeignKey(movement => movement.ReversesMovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(movement => new { movement.SourceType, movement.SourceItemId, movement.Leg })
            .IsUnique().HasDatabaseName("UX_StockMovements_Source");
        builder.HasIndex(movement => movement.ReversesMovementId)
            .IsUnique().HasFilter("[ReversesMovementId] IS NOT NULL").HasDatabaseName("UX_StockMovements_ReversesMovementId");
        builder.HasIndex(movement => new { movement.WarehouseId, movement.ProductId, movement.OccurredAt, movement.Id });
        builder.HasIndex(movement => new { movement.OccurredAt, movement.WarehouseId });
    }
}
