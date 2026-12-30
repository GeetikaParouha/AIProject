using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Security;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions", table =>
            table.HasCheckConstraint("CK_Permissions_Code", "LEN([Code]) > 0"));

        builder.HasKey(permission => permission.PermissionId);
        builder.Property(permission => permission.Code).HasColumnType("varchar(80)").HasMaxLength(80).IsRequired();
        builder.Property(permission => permission.Description).HasMaxLength(200).IsRequired();
        builder.Property(permission => permission.IsActive).HasDefaultValue(true);
        builder.HasIndex(permission => permission.Code).IsUnique();
    }
}
