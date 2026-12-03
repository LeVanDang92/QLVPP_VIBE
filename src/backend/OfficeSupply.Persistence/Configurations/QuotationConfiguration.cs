using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> builder)
    {
        builder.ToTable("Quotations", "supplier", table =>
        {
            table.HasCheckConstraint("CK_Quotations_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Submitted', N'Accepted', N'Rejected', N'Cancelled')");
            table.HasCheckConstraint("CK_Quotations_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Number).HasMaxLength(30).IsRequired();
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(row => row.Currency).HasColumnType("char(3)").IsRequired();
        builder.Property(row => row.ValidUntil).HasColumnType("date").IsRequired();
        builder.Property(row => row.Notes).HasMaxLength(1000);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => row.Number).IsUnique();
        builder.HasIndex(row => new { row.SupplierId, row.Status });
        builder.HasIndex(row => new { row.ValidUntil, row.Id });
        builder.HasIndex(row => new { row.CreatedAt, row.Id });
        builder.HasOne<Supplier>().WithMany().HasForeignKey(row => row.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Items).WithOne().HasForeignKey(row => row.QuotationId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(row => row.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
