using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermissions", "identity", table =>
            table.HasCheckConstraint("CK_RolePermissions_Scope", "[Scope] IN ('Own', 'Department', 'Assigned', 'All')"));
        builder.HasKey(grant => new { grant.RoleId, grant.PermissionId, grant.Scope });
        builder.Property(grant => grant.Scope).HasConversion<string>().HasMaxLength(32);
        builder.HasOne<ApplicationRole>().WithMany().HasForeignKey(grant => grant.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Permission>().WithMany().HasForeignKey(grant => grant.PermissionId).OnDelete(DeleteBehavior.Restrict);
    }
}
