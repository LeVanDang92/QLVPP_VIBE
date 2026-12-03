using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class ApprovalActionConfiguration : IEntityTypeConfiguration<ApprovalAction>
{
    private const string Statuses = "N'Draft', N'PendingApproval', N'Approved', N'Rejected', N'Returned', N'Cancelled', N'PartiallyFulfilled', N'Fulfilled'";

    public void Configure(EntityTypeBuilder<ApprovalAction> builder)
    {
        builder.ToTable("ApprovalActions", "procurement", table =>
        {
            table.HasCheckConstraint("CK_ApprovalActions_FromStatus", $"[FromStatus] COLLATE Latin1_General_100_BIN2 IN ({Statuses})");
            table.HasCheckConstraint("CK_ApprovalActions_ToStatus", $"[ToStatus] COLLATE Latin1_General_100_BIN2 IN ({Statuses})");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.FromStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.ToStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.Reason).HasMaxLength(1000);
        builder.HasIndex(row => new { row.RequisitionId, row.OccurredAt, row.Id });
        builder.HasOne<Requisition>().WithMany().HasForeignKey(row => row.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
