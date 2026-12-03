using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Persistence.Numbering;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class DocumentCounterConfiguration : IEntityTypeConfiguration<DocumentCounter>
{
    public void Configure(EntityTypeBuilder<DocumentCounter> builder)
    {
        builder.ToTable("DocumentCounters", "system", table =>
        {
            table.HasCheckConstraint("CK_DocumentCounters_LastNumber", "[LastNumber] >= 1");
            table.HasCheckConstraint("CK_DocumentCounters_Period",
                "[Period] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND TRY_CONVERT(date, [Period] + '01', 112) IS NOT NULL");
        });
        builder.HasKey(counter => new { counter.DocumentType, counter.Period });
        builder.Property(counter => counter.DocumentType).HasMaxLength(50).IsRequired();
        builder.Property(counter => counter.Period).HasColumnType("char(6)").IsRequired();
        builder.Property(counter => counter.LastNumber).HasColumnType("bigint").IsRequired();
        builder.Property(counter => counter.RowVersion).IsRowVersion().IsRequired();
    }
}
