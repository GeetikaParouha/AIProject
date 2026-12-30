using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.API.Authorization;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Administration.Roles;

namespace ServiceDesk.API.Controllers;

[Route("api/v1")]
[Authorize(Policy = Policies.RequireAdmin)]
public sealed class RolesController(IRoleAdminService roleAdminService) : ApiControllerBase
{
    [HttpGet("roles")]
    public async Task<IActionResult> ListRoles(CancellationToken cancellationToken)
    {
        var result = await roleAdminService.ListRolesAsync(cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet("permissions")]
    public async Task<IActionResult> ListPermissions(CancellationToken cancellationToken)
    {
        var result = await roleAdminService.ListPermissionsAsync(cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPut("roles/{roleId:guid}/permissions")]
    public async Task<IActionResult> UpdateRolePermissions(
        Guid roleId,
        [FromBody] UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        var actorUserId = CurrentUserId;
        if (actorUserId is null)
        {
            return Problem(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."));
        }

        var result = await roleAdminService.UpdateRolePermissionsAsync(
            actorUserId.Value,
            roleId,
            TraceId,
            request,
            cancellationToken);
        return FromResult(result, Ok);
    }
}
