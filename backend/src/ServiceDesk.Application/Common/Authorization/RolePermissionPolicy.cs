namespace ServiceDesk.Application.Common.Authorization;

public static class RolePermissionPolicy
{
    /// <summary>
    /// Elevated support, report and audit permissions are explicit staff grants. The Employee role
    /// represents the requester portal and must never receive them, even if a user holds both roles.
    /// </summary>
    public static bool CanGrantElevatedPermissions(string roleName) =>
        roleName is AppRoles.SupportAgent or AppRoles.TeamLead or AppRoles.Administrator;
}
