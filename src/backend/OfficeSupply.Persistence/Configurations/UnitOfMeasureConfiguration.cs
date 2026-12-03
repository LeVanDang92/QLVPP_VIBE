using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("UnitsOfMeasure", "catalog");
        builder.HasKey(unit => unit.Id);
        builder.Property(unit => unit.Id).ValueGeneratedNever();
        builder.Property(unit => unit.Code).HasMaxLength(50).IsRequired();
        builder.Property(unit => unit.Name).HasMaxLength(200).IsRequired();
        builder.HasIndex(unit => unit.Code).IsUnique().HasDatabaseName("UX_UnitsOfMeasure_Code");
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
