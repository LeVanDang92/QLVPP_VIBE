using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("StockReservations", "inventory", table => table.HasCheckConstraint(
            "CK_StockReservations_Quantities", """
            [Quantity] > 0 AND [ConsumedQuantity] >= 0 AND [ReleasedQuantity] >= 0
            AND [ConsumedQuantity] + [ReleasedQuantity] <= [Quantity]
            """));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Quantity).HasPrecision(18, 3);
        builder.Property(row => row.ConsumedQuantity).HasPrecision(18, 3);
        builder.Property(row => row.ReleasedQuantity).HasPrecision(18, 3);
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
        builder.Ignore(row => row.ActiveHeld);
        builder.HasOne<RequisitionItem>().WithMany().HasForeignKey(row => row.RequisitionItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(row => row.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.RequisitionItemId, row.WarehouseId });
        builder.HasIndex(row => new { row.WarehouseId, row.RequisitionItemId });
    }
}
