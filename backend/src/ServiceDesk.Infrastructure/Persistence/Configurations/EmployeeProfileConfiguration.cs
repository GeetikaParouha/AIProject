using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Departments;
using ServiceDesk.Domain.Employees;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class EmployeeProfileConfiguration : IEntityTypeConfiguration<EmployeeProfile>
{
    public void Configure(EntityTypeBuilder<EmployeeProfile> builder)
    {
        builder.ToTable("EmployeeProfiles", table =>
            table.HasCheckConstraint(
                "CK_EmployeeProfiles_Code_Name",
                "LEN([EmployeeCode]) > 0 AND LEN([FullName]) > 0"));

        builder.HasKey(profile => profile.EmployeeId);
        builder.Property(profile => profile.EmployeeCode).HasMaxLength(32).IsRequired();
        builder.Property(profile => profile.FullName).HasMaxLength(150).IsRequired();
        builder.Property(profile => profile.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(profile => profile.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(profile => profile.RowVersion).IsRowVersion();

        builder.HasIndex(profile => profile.UserId).IsUnique();
        builder.HasIndex(profile => profile.EmployeeCode).IsUnique();

        builder.HasOne<ApplicationUser>()
            .WithOne(user => user.EmployeeProfile)
            .HasForeignKey<EmployeeProfile>(profile => profile.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(profile => profile.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
