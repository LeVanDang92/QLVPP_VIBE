using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class PurchaseAllocationConfiguration : IEntityTypeConfiguration<PurchaseAllocation>
{
    public void Configure(EntityTypeBuilder<PurchaseAllocation> builder)
    {
        builder.ToTable("PurchaseAllocations", "procurement", table =>
            table.HasCheckConstraint("CK_PurchaseAllocations_Quantities",
                "[Quantity] > 0 AND [ReceivedQuantity] >= 0 AND [CancelledQuantity] >= 0 AND [ReceivedQuantity] + [CancelledQuantity] <= [Quantity]"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Quantity).HasPrecision(18, 3);
        builder.Property(row => row.ReceivedQuantity).HasPrecision(18, 3);
        builder.Property(row => row.CancelledQuantity).HasPrecision(18, 3);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => new { row.PurchaseOrderItemId, row.RequisitionItemId }).IsUnique();
        builder.HasIndex(row => new { row.RequisitionItemId, row.PurchaseOrderItemId });
        builder.HasOne<RequisitionItem>().WithMany().HasForeignKey(row => row.RequisitionItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
