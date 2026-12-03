using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class PurchaseOrderItemConfiguration : IEntityTypeConfiguration<PurchaseOrderItem>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderItem> builder)
    {
        builder.ToTable("PurchaseOrderItems", "procurement", table =>
            table.HasCheckConstraint("CK_PurchaseOrderItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Quantity).HasPrecision(18, 3).IsRequired();
        builder.Property(row => row.UnitPrice).HasPrecision(19, 4).IsRequired();
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => new { row.PurchaseOrderId, row.ProductId }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(row => row.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<QuotationItem>().WithMany().HasForeignKey(row => row.QuotationItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierProductPrice>().WithMany().HasForeignKey(row => row.PriceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Allocations).WithOne().HasForeignKey(row => row.PurchaseOrderItemId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(row => row.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
