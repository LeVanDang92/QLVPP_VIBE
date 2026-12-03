using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class RequisitionConfiguration : IEntityTypeConfiguration<Requisition>
{
    public void Configure(EntityTypeBuilder<Requisition> builder)
    {
        builder.ToTable("Requisitions", "procurement", table => table.HasCheckConstraint("CK_Requisitions_Status", """
            [Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft', N'PendingApproval', N'Approved', N'Rejected', N'Returned', N'Cancelled', N'PartiallyFulfilled', N'Fulfilled')
            """));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Number).HasMaxLength(30).IsRequired();
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(row => row.Notes).HasMaxLength(1000);
        builder.Property<byte[]>("RowVersion").IsRowVersion().IsRequired();
        builder.HasIndex(row => row.Number).IsUnique().HasDatabaseName("UX_Requisitions_Number");
        builder.HasIndex(row => new { row.CycleId, row.DepartmentId }).IsUnique()
            .HasFilter("[Status] <> N'Cancelled' AND [Status] <> N'Rejected'")
            .HasDatabaseName("UX_Requisitions_ActiveCycleDepartment");
        builder.HasIndex(row => new { row.DepartmentId, row.CycleId, row.Status });
        builder.HasOne<OrderCycle>().WithMany().HasForeignKey(row => row.CycleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(row => row.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.RequestedBy).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.AssignedApproverId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Items).WithOne().HasForeignKey(row => row.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(row => row.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
