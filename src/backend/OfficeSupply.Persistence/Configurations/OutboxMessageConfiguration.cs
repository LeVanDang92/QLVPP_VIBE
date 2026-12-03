using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Persistence.Outbox;

namespace OfficeSupply.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages", "notification", table =>
        {
            table.HasCheckConstraint("CK_OutboxMessages_Status",
                "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Pending', N'Processing', N'Sent', N'DeadLetter')");
            table.HasCheckConstraint("CK_OutboxMessages_Attempts", "[Attempts] >= 0");
            table.HasCheckConstraint("CK_OutboxMessages_Payload", "ISJSON([Payload]) = 1");
        });
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.EventKey).HasMaxLength(OutboxContent.MaximumEventKeyLength).IsRequired();
        builder.Property(message => message.Type).HasMaxLength(OutboxContent.MaximumTypeLength).IsRequired();
        builder.Property(message => message.Payload).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(message => message.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(message => message.LastError).HasMaxLength(1000);

        builder.HasIndex(message => message.EventKey).IsUnique().HasDatabaseName("UX_OutboxMessages_EventKey");
        builder.HasIndex(message => new { message.Status, message.NextAttemptAt })
            .HasDatabaseName("IX_OutboxMessages_Status_NextAttemptAt");
    }
}
