using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(user => user.Id).ValueGeneratedNever();
        builder.Property(user => user.UserName).IsRequired();
        builder.Property(user => user.NormalizedUserName).IsRequired();
        builder.Property(user => user.Email).IsRequired();
        builder.Property(user => user.NormalizedEmail).IsRequired();
        builder.HasIndex(user => user.NormalizedUserName).IsUnique().HasDatabaseName("UX_Users_NormalizedUserName");
        builder.HasIndex(user => user.NormalizedEmail).IsUnique().HasDatabaseName("UX_Users_NormalizedEmail");
        builder.HasIndex(user => user.EmployeeId).IsUnique().HasFilter("[EmployeeId] IS NOT NULL")
            .HasDatabaseName("UX_Users_EmployeeId");
        builder.HasOne<Employee>().WithMany().HasForeignKey(user => user.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
