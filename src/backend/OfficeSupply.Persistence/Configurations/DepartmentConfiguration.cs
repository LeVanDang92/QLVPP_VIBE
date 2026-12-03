using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments", "organization");
        builder.HasKey(department => department.Id);
        builder.Property(department => department.Id).ValueGeneratedNever();
        builder.Property(department => department.Code).HasMaxLength(50).IsRequired();
        builder.Property(department => department.Name).HasMaxLength(200).IsRequired();
        builder.HasIndex(department => department.Code).IsUnique().HasDatabaseName("UX_Departments_Code");
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
