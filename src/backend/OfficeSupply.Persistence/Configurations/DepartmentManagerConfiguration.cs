using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class DepartmentManagerConfiguration : IEntityTypeConfiguration<DepartmentManager>
{
    public void Configure(EntityTypeBuilder<DepartmentManager> builder)
    {
        builder.ToTable("DepartmentManagers", "organization");
        builder.HasKey(manager => new { manager.DepartmentId, manager.UserId });
        builder.HasOne<Department>().WithMany().HasForeignKey(manager => manager.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(manager => manager.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
