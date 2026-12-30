using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(user => user.IsActive).HasDefaultValue(true);
        builder.Property(user => user.SecurityVersion).HasDefaultValue(1);
        builder.Property(user => user.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(user => user.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.ToTable(table => table.HasCheckConstraint("CK_AspNetUsers_SecurityVersion", "[SecurityVersion] >= 1"));
    }
}
