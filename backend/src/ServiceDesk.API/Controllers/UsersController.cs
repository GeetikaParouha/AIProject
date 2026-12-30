using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.API.Authorization;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Administration.Users;

namespace ServiceDesk.API.Controllers;

[Route("api/v1/users")]
[Authorize(Policy = Policies.RequireAdmin)]
public sealed class UsersController(IUserAdminService userAdminService) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? direction = null,
        CancellationToken cancellationToken = default)
    {
        var result = await userAdminService.ListAsync(
            page,
            pageSize,
            search,
            sort,
            direction,
            cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet("{userId:guid}")]
    public async Task<IActionResult> Get(Guid userId, CancellationToken cancellationToken)
    {
        var result = await userAdminService.GetAsync(userId, cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        var actorUserId = CurrentUserId;
        if (actorUserId is null)
        {
            return Unauthenticated();
        }

        var result = await userAdminService.CreateAsync(actorUserId.Value, TraceId, request, cancellationToken);

        return FromResult(
            result,
            user => Created($"/api/v1/users/{user.Id}", user));
    }

    [HttpPut("{userId:guid}")]
    public async Task<IActionResult> Update(
        Guid userId,
        [FromBody] UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        var actorUserId = CurrentUserId;
        if (actorUserId is null)
        {
            return Unauthenticated();
        }

        var result = await userAdminService.UpdateAsync(actorUserId.Value, userId, TraceId, request, cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPatch("{userId:guid}/status")]
    public async Task<IActionResult> SetStatus(
        Guid userId,
        [FromBody] UpdateUserStatusRequest request,
        CancellationToken cancellationToken)
    {
        var actorUserId = CurrentUserId;
        if (actorUserId is null)
        {
            return Unauthenticated();
        }

        var result = await userAdminService.SetStatusAsync(
            actorUserId.Value,
            userId,
            request.IsActive!.Value,
            TraceId,
            cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost("{userId:guid}/revoke-sessions")]
    public async Task<IActionResult> RevokeSessions(Guid userId, CancellationToken cancellationToken)
    {
        var actorUserId = CurrentUserId;
        if (actorUserId is null)
        {
            return Unauthenticated();
        }

        var result = await userAdminService.RevokeSessionsAsync(actorUserId.Value, userId, TraceId, cancellationToken);
        return FromResult(result, NoContent());
    }

    private IActionResult Unauthenticated() =>
        Problem(ServiceError.Unauthorized(
            "AUTH_UNAUTHENTICATED",
            "Authentication required",
            "Sign in to continue."));
}
