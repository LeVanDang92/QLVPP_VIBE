using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class OrderCycleConfiguration : IEntityTypeConfiguration<OrderCycle>
{
    public void Configure(EntityTypeBuilder<OrderCycle> builder)
    {
        builder.ToTable("OrderCycles", "procurement", table =>
        {
            table.HasCheckConstraint("CK_OrderCycles_Status",
                "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Open', N'Closed')");
            table.HasCheckConstraint("CK_OrderCycles_Code", """
                DATALENGTH([Code]) = 14 AND [Code] COLLATE Latin1_General_100_BIN2 LIKE N'[0-9][0-9][0-9][0-9]-[0-9][0-9]'
                AND TRY_CONVERT(date, [Code] + N'-01', 23) IS NOT NULL
                """);
        });
        builder.HasKey(cycle => cycle.Id);
        builder.Property(cycle => cycle.Id).ValueGeneratedNever();
        builder.Property(cycle => cycle.Code).HasMaxLength(50).IsRequired();
        builder.Property(cycle => cycle.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(cycle => cycle.ReopenedReason).HasMaxLength(1000);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(cycle => cycle.Code).IsUnique().HasDatabaseName("UX_OrderCycles_Code");
    }
}
