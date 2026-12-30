using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ServiceDesk.Application.Common.Interfaces;

namespace ServiceDesk.API.Authorization;

/// <summary>
/// Evaluates role and permission requirements against current database state rather than claims in
/// the access token, so role or permission changes take effect immediately.
/// </summary>
public sealed class CurrentUserAuthorizationHandler(
    IUserAccessService accessService,
    IHttpContextAccessor httpContextAccessor) : IAuthorizationHandler
{
    private const string SnapshotKey = "ServiceDesk.UserAccessSnapshot";

    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var httpContext = context.Resource as HttpContext ?? httpContextAccessor.HttpContext;
        var cancellationToken = httpContext?.RequestAborted ?? CancellationToken.None;
        var snapshot = await GetSnapshotAsync(httpContext, context.User, cancellationToken);

        if (snapshot is null || !snapshot.IsActive)
        {
            return;
        }

        foreach (var requirement in context.PendingRequirements.ToArray())
        {
            switch (requirement)
            {
                case RoleRequirement roleRequirement when snapshot.Roles.Contains(roleRequirement.Role, StringComparer.Ordinal):
                    context.Succeed(requirement);
                    break;
                case PermissionRequirement permissionRequirement when snapshot.Permissions.Contains(permissionRequirement.Permission, StringComparer.Ordinal):
                    context.Succeed(requirement);
                    break;
            }
        }
    }

    private async Task<UserAccessSnapshot?> GetSnapshotAsync(
        HttpContext? httpContext,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (httpContext?.Items[SnapshotKey] is UserAccessSnapshot cached)
        {
            return cached;
        }

        var userId = user.GetUserId();
        if (userId is null)
        {
            return null;
        }

        var snapshot = await accessService.GetAccessAsync(userId.Value, cancellationToken);

        if (httpContext is not null && snapshot is not null)
        {
            httpContext.Items[SnapshotKey] = snapshot;
        }

        return snapshot;
    }
}
