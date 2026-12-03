using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalances", "inventory", table =>
            table.HasCheckConstraint("CK_StockBalances_Quantities", "[OnHand] >= [Reserved] AND [Reserved] >= 0"));
        builder.HasKey(balance => new { balance.WarehouseId, balance.ProductId });
        builder.Property(balance => balance.WarehouseId).ValueGeneratedNever();
        builder.Property(balance => balance.ProductId).ValueGeneratedNever();
        builder.Property(balance => balance.OnHand).HasPrecision(18, 3);
        builder.Property(balance => balance.Reserved).HasPrecision(18, 3);
        builder.Property(balance => balance.CreatedAt);
        builder.Property(balance => balance.CreatedBy);
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
        builder.Ignore(balance => balance.Available);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(balance => balance.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(balance => balance.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
