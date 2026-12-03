using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers", "supplier");
        builder.HasKey(supplier => supplier.Id);
        builder.Property(supplier => supplier.Id).ValueGeneratedNever();
        builder.Property(supplier => supplier.Code).HasMaxLength(50).IsRequired();
        builder.Property(supplier => supplier.Name).HasMaxLength(200).IsRequired();
        builder.Property(supplier => supplier.Email).HasMaxLength(256);
        builder.Property(supplier => supplier.Phone).HasMaxLength(32);
        builder.Property(supplier => supplier.Address).HasMaxLength(1000);
        builder.HasIndex(supplier => supplier.Code).IsUnique().HasDatabaseName("UX_Suppliers_Code");
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
