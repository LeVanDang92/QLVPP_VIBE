using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", "system");
        builder.HasKey(log => log.Id);
        builder.Property(log => log.Id).ValueGeneratedNever();
        builder.Property(log => log.Action).IsRequired().HasMaxLength(100);
        builder.Property(log => log.ResourceType).IsRequired().HasMaxLength(100);
        builder.Property(log => log.CorrelationId).IsRequired().HasMaxLength(128);
        builder.Property(log => log.Reason).HasMaxLength(1000);
        builder.HasIndex(log => new { log.OccurredAt, log.Id });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(log => log.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
