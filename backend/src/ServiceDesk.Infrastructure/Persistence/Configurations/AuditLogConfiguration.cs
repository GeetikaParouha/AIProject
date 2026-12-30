using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", table =>
            table.HasCheckConstraint("CK_AuditLogs_ActorKind", "[ActorKind] IN ('User', 'System')"));

        builder.HasKey(audit => audit.AuditId);
        builder.Property(audit => audit.ActorKind).HasColumnType("varchar(10)").HasMaxLength(10).IsRequired();
        builder.Property(audit => audit.EntityType).HasColumnType("varchar(80)").HasMaxLength(80).IsRequired();
        builder.Property(audit => audit.EntityId).HasMaxLength(64).IsRequired();
        builder.Property(audit => audit.Action).HasColumnType("varchar(80)").HasMaxLength(80).IsRequired();
        builder.Property(audit => audit.FromState).HasColumnType("varchar(64)").HasMaxLength(64);
        builder.Property(audit => audit.ToState).HasColumnType("varchar(64)").HasMaxLength(64);
        builder.Property(audit => audit.SafeMetadataJson).HasColumnType("nvarchar(max)");
        builder.Property(audit => audit.TraceId).HasColumnType("varchar(128)").HasMaxLength(128);
        builder.Property(audit => audit.OccurredAtUtc).HasColumnType("datetime2(7)");

        builder.HasIndex(audit => new { audit.EntityType, audit.EntityId, audit.OccurredAtUtc });

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(audit => audit.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
