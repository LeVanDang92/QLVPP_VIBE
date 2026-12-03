using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class ApplicationRoleConfiguration : IEntityTypeConfiguration<ApplicationRole>
{
    public void Configure(EntityTypeBuilder<ApplicationRole> builder)
    {
        builder.Property(role => role.Id).ValueGeneratedNever();
        builder.Property(role => role.Name).IsRequired();
        builder.Property(role => role.NormalizedName).IsRequired();
        builder.HasIndex(role => role.NormalizedName).IsUnique().HasDatabaseName("UX_Roles_NormalizedName");
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
