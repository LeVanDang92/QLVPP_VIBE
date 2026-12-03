using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class SupplierProductPriceConfiguration : IEntityTypeConfiguration<SupplierProductPrice>
{
    internal const string KeyDateIndex = "UX_SupplierProductPrices_KeyDate";

    public void Configure(EntityTypeBuilder<SupplierProductPrice> builder)
    {
        builder.ToTable("SupplierProductPrices", "supplier", table =>
        {
            table.HasCheckConstraint("CK_SupplierProductPrices_Period", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
            table.HasCheckConstraint("CK_SupplierProductPrices_UnitPrice", "[UnitPrice] > 0");
            table.HasCheckConstraint("CK_SupplierProductPrices_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.UnitPrice).HasPrecision(19, 4);
        builder.Property(row => row.Currency).HasColumnType("char(3)").IsRequired();
        builder.Property(row => row.EffectiveFrom).HasColumnType("date");
        builder.Property(row => row.EffectiveTo).HasColumnType("date");
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => new { row.SupplierId, row.ProductId, row.Currency, row.EffectiveFrom })
            .IsUnique().HasDatabaseName(KeyDateIndex);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(row => row.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(row => row.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<QuotationItem>().WithMany().HasForeignKey(row => row.QuotationItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
