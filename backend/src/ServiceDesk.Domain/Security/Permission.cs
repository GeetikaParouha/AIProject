namespace ServiceDesk.Domain.Security;

public sealed class Permission
{
    public long PermissionId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
