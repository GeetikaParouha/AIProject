using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Departments;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments", table =>
            table.HasCheckConstraint("CK_Departments_Code_Name", "LEN([Code]) > 0 AND LEN([Name]) > 0"));

        builder.HasKey(department => department.DepartmentId);
        builder.Property(department => department.Code).HasColumnType("varchar(20)").HasMaxLength(20).IsRequired();
        builder.Property(department => department.Name).HasMaxLength(100).IsRequired();
        builder.Property(department => department.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(department => department.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(department => department.RowVersion).IsRowVersion();
        builder.HasIndex(department => department.Code).IsUnique();
    }
}
