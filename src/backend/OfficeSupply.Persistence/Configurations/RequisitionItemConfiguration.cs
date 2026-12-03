using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class RequisitionItemConfiguration : IEntityTypeConfiguration<RequisitionItem>
{
    public void Configure(EntityTypeBuilder<RequisitionItem> builder)
    {
        builder.ToTable("RequisitionItems", "procurement", table =>
            table.HasCheckConstraint("CK_RequisitionItems_Quantity", "[Quantity] > 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Quantity).HasPrecision(18, 3).IsRequired();
        builder.Property(row => row.Reason).HasMaxLength(1000);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => new { row.RequisitionId, row.ProductId }).IsUnique()
            .HasDatabaseName("UX_RequisitionItems_RequisitionProduct");
        builder.HasOne<Product>().WithMany().HasForeignKey(row => row.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(row => row.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
    }
}
