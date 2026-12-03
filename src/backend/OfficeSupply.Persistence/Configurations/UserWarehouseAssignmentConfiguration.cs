using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class UserWarehouseAssignmentConfiguration : IEntityTypeConfiguration<UserWarehouseAssignment>
{
    public void Configure(EntityTypeBuilder<UserWarehouseAssignment> builder)
    {
        builder.ToTable("UserWarehouseAssignments", "identity");
        builder.HasKey(assignment => new { assignment.UserId, assignment.WarehouseId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(assignment => assignment.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(assignment => assignment.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(assignment => assignment.WarehouseId);
    }
}
