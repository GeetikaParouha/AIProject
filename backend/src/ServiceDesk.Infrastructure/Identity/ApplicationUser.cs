using Microsoft.AspNetCore.Identity;
using ServiceDesk.Domain.Employees;

namespace ServiceDesk.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;

    public int SecurityVersion { get; set; } = 1;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public EmployeeProfile? EmployeeProfile { get; set; }
}
