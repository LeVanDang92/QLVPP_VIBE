using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("Warehouses", "inventory");
        builder.HasKey(warehouse => warehouse.Id);
        builder.Property(warehouse => warehouse.Id).ValueGeneratedNever();
        builder.Property(warehouse => warehouse.Code).HasMaxLength(50).IsRequired();
        builder.Property(warehouse => warehouse.Name).HasMaxLength(200).IsRequired();
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
        builder.Ignore(warehouse => warehouse.IsCentral);

        builder.HasOne<Department>().WithMany().HasForeignKey(warehouse => warehouse.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Warehouses_Departments_DepartmentId");
        builder.HasIndex(warehouse => warehouse.Code).IsUnique().HasDatabaseName("UX_Warehouses_Code");
        builder.HasIndex(warehouse => warehouse.IsActive).IsUnique().HasFilter("[IsActive] = 1 AND [DepartmentId] IS NULL")
            .HasDatabaseName("UX_Warehouses_ActiveCentral");
        builder.HasIndex(warehouse => warehouse.DepartmentId, "IX_Warehouses_DepartmentId");
        builder.HasIndex(warehouse => warehouse.DepartmentId, "UX_Warehouses_ActiveDepartment").IsUnique()
            .HasFilter("[IsActive] = 1 AND [DepartmentId] IS NOT NULL");
    }
}
