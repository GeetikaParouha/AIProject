using Microsoft.AspNetCore.Authorization;
using ServiceDesk.Application.Common.Authorization;

namespace ServiceDesk.API.Authorization;

public static class Policies
{
    public const string RequireAdmin = "RequireAdmin";

    public static string ForPermission(string permission) => $"Permission:{permission}";
}

public sealed record RoleRequirement(string Role) : IAuthorizationRequirement;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public static class AuthorizationPolicies
{
    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(
            Policies.RequireAdmin,
            policy => policy.AddRequirements(new RoleRequirement(AppRoles.Administrator)));

        foreach (var permission in AppPermissions.Catalog)
        {
            options.AddPolicy(
                Policies.ForPermission(permission.Code),
                policy => policy.AddRequirements(new PermissionRequirement(permission.Code)));
        }
    }
}
