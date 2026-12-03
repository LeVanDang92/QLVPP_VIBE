using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyRecords", "system");
        builder.HasKey(record => new { record.UserId, record.Operation, record.Key });
        builder.Property(record => record.Operation).HasMaxLength(100);
        builder.Property(record => record.Key).HasMaxLength(100);
        builder.Property(record => record.RequestHash).HasColumnType("binary(32)");
        builder.HasIndex(record => record.ExpiresAt);
    }
}
