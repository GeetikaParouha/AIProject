using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Identity;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens", table =>
            table.HasCheckConstraint("CK_RefreshTokens_HashLength", "DATALENGTH([TokenHash]) = 32"));

        builder.HasKey(token => token.TokenId);
        builder.Property(token => token.TokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(token => token.RevokedReason).HasMaxLength(200);
        builder.Property(token => token.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(token => token.ExpiresAtUtc).HasColumnType("datetime2(7)");
        builder.Property(token => token.RevokedAtUtc).HasColumnType("datetime2(7)");

        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasIndex(token => new { token.UserId, token.FamilyId });

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(token => token.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
