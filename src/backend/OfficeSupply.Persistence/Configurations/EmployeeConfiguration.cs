using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees", "organization");
        builder.HasKey(employee => employee.Id);
        builder.Property(employee => employee.Id).ValueGeneratedNever();
        builder.Property(employee => employee.Code).HasMaxLength(50).IsRequired();
        builder.Property(employee => employee.Name).HasMaxLength(200).IsRequired();
        builder.Property(employee => employee.Email).HasMaxLength(256).IsRequired();
        builder.HasIndex(employee => employee.Code).IsUnique().HasDatabaseName("UX_Employees_Code");
        builder.HasOne<Department>().WithMany().HasForeignKey(employee => employee.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<byte[]>("RowVersion").IsRequired().IsRowVersion();
    }
}
