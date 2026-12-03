using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class QuotationItemConfiguration : IEntityTypeConfiguration<QuotationItem>
{
    public void Configure(EntityTypeBuilder<QuotationItem> builder)
    {
        builder.ToTable("QuotationItems", "supplier", table =>
            table.HasCheckConstraint("CK_QuotationItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Quantity).HasPrecision(18, 3).IsRequired();
        builder.Property(row => row.UnitPrice).HasPrecision(19, 4).IsRequired();
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => new { row.QuotationId, row.ProductId }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(row => row.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(row => row.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
    }
}
