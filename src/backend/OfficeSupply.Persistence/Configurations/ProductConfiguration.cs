using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", "catalog", table =>
            table.HasCheckConstraint("CK_Products_MinimumStockLevel", "[MinimumStockLevel] >= 0"));
        builder.HasKey(product => product.Id);
        builder.Property(product => product.Id).ValueGeneratedNever();
        builder.Property(product => product.Code).HasMaxLength(50).IsRequired();
        builder.Property(product => product.Name).HasMaxLength(200).IsRequired();
        builder.Property(product => product.Description).HasMaxLength(1000);
        builder.Property(product => product.MinimumStockLevel).HasPrecision(18, 3);
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();

        builder.HasIndex(product => product.Code).IsUnique().HasDatabaseName("UX_Products_Code");
        builder.HasIndex(product => product.CategoryId).HasDatabaseName("IX_Products_CategoryId");
        builder.HasIndex(product => product.UnitOfMeasureId).HasDatabaseName("IX_Products_UnitOfMeasureId");
        builder.HasOne<Category>().WithMany().HasForeignKey(product => product.CategoryId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Products_Categories_CategoryId");
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(product => product.UnitOfMeasureId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Products_UnitsOfMeasure_UnitOfMeasureId");
    }
}
