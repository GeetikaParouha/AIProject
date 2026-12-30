namespace ServiceDesk.Domain.Security;

public sealed class RolePermission
{
    public Guid RoleId { get; set; }

    public long PermissionId { get; set; }
}
