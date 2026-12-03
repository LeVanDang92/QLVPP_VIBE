using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PurchaseOrders", "procurement", table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrders_Status", """
                [Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'Confirmed', N'PartiallyReceived', N'Received', N'Closed', N'Cancelled')
                """);
            table.HasCheckConstraint("CK_PurchaseOrders_Currency", "[Currency] COLLATE Latin1_General_100_BIN2 = 'VND'");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Number).HasMaxLength(30).IsRequired();
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(row => row.Currency).HasColumnType("char(3)").IsRequired();
        builder.Property(row => row.OrderedAt).HasColumnType("datetimeoffset(7)");
        builder.Property(row => row.ExpectedDate).HasColumnType("date");
        builder.Property(row => row.Notes).HasMaxLength(1000);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => row.Number).IsUnique();
        builder.HasIndex(row => new { row.SupplierId, row.Status });
        builder.HasOne<Supplier>().WithMany().HasForeignKey(row => row.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(row => row.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Items).WithOne().HasForeignKey(row => row.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(row => row.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
