using ServiceDesk.Domain.Common;

namespace ServiceDesk.Domain.Employees;

public sealed class EmployeeProfile : IAuditable
{
    public long EmployeeId { get; set; }

    public Guid UserId { get; set; }

    public string EmployeeCode { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public long DepartmentId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public Guid? UpdatedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
