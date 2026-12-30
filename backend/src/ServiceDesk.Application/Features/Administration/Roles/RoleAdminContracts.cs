using System.ComponentModel.DataAnnotations;
using ServiceDesk.Application.Common.Models;

namespace ServiceDesk.Application.Features.Administration.Roles;

public sealed record PermissionDto(string Id, string Code, string Description);

public sealed record RoleDto(string Id, string Name, IReadOnlyList<PermissionDto> Permissions);

public sealed record UpdateRolePermissionsRequest
{
    [Required]
    public IReadOnlyList<string> PermissionIds { get; init; } = [];
}

public interface IRoleAdminService
{
    Task<Result<IReadOnlyList<RoleDto>>> ListRolesAsync(CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<PermissionDto>>> ListPermissionsAsync(CancellationToken cancellationToken);

    Task<Result<RoleDto>> UpdateRolePermissionsAsync(
        Guid actorUserId,
        Guid roleId,
        string? traceId,
        UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken);
}
