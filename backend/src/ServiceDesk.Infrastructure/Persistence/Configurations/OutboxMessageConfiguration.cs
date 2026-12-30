using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Notifications;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages", table =>
        {
            table.HasCheckConstraint(
                "CK_OutboxMessages_Status",
                "[Status] IN ('Pending', 'Processing', 'Complete', 'Failed')");
            table.HasCheckConstraint("CK_OutboxMessages_Attempts", "[Attempts] >= 0");
        });

        builder.HasKey(message => message.EventId);
        builder.Property(message => message.EventKey).HasMaxLength(200).IsRequired();
        builder.Property(message => message.EventType).HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        builder.Property(message => message.EntityId).HasMaxLength(64).IsRequired();
        builder.Property(message => message.MinimalPayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(message => message.Attempts).HasDefaultValue(0);
        builder.Property(message => message.Status).HasColumnType("varchar(20)").HasMaxLength(20).HasDefaultValue(OutboxMessage.StatusPending);
        builder.Property(message => message.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(message => message.NextAttemptUtc).HasColumnType("datetime2(7)");
        builder.Property(message => message.LeaseUntilUtc).HasColumnType("datetime2(7)");

        builder.HasIndex(message => message.EventKey).IsUnique();
        builder.HasIndex(message => new { message.Status, message.NextAttemptUtc, message.LeaseUntilUtc });
    }
}
