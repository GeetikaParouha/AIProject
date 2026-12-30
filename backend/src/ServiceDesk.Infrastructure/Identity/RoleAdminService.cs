using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Administration.Roles;
using ServiceDesk.Domain.Security;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

public sealed class RoleAdminService(
    RoleManager<IdentityRole<Guid>> roleManager,
    ServiceDeskDbContext dbContext,
    IClock clock) : IRoleAdminService
{
    public async Task<Result<IReadOnlyList<RoleDto>>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await roleManager.Roles
            .AsNoTracking()
            .OrderBy(role => role.Name)
            .ToListAsync(cancellationToken);

        var rolePermissions = await (
                from rolePermission in dbContext.RolePermissions.AsNoTracking()
                join permission in dbContext.Permissions.AsNoTracking()
                    on rolePermission.PermissionId equals permission.PermissionId
                where permission.IsActive
                orderby permission.Code
                select new
                {
                    rolePermission.RoleId,
                    PermissionId = permission.PermissionId,
                    permission.Code,
                    permission.Description,
                })
            .ToListAsync(cancellationToken);

        var permissionsByRole = rolePermissions
            .GroupBy(row => row.RoleId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<PermissionDto>)group
                    .Select(row => new PermissionDto(
                        row.PermissionId.ToString(CultureInfo.InvariantCulture),
                        row.Code,
                        row.Description))
                    .ToArray());

        var result = roles
            .Select(role => new RoleDto(
                role.Id.ToString(),
                role.Name ?? string.Empty,
                permissionsByRole.GetValueOrDefault(role.Id, [])))
            .ToArray();

        return Result<IReadOnlyList<RoleDto>>.Success(result);
    }

    public async Task<Result<IReadOnlyList<PermissionDto>>> ListPermissionsAsync(CancellationToken cancellationToken)
    {
        var permissions = await dbContext.Permissions
            .AsNoTracking()
            .Where(permission => permission.IsActive)
            .OrderBy(permission => permission.Code)
            .Select(permission => new PermissionDto(
                permission.PermissionId.ToString(CultureInfo.InvariantCulture),
                permission.Code,
                permission.Description))
            .ToListAsync(cancellationToken);

        return Result<IReadOnlyList<PermissionDto>>.Success(permissions);
    }

    public async Task<Result<RoleDto>> UpdateRolePermissionsAsync(
        Guid actorUserId,
        Guid roleId,
        string? traceId,
        UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        var role = await roleManager.FindByIdAsync(roleId.ToString());
        if (role is null)
        {
            return Result<RoleDto>.Failure(ServiceError.NotFound(
                "ROLE_NOT_FOUND",
                "Role not found",
                "The requested role does not exist."));
        }

        if (!RolePermissionPolicy.CanGrantElevatedPermissions(role.Name ?? string.Empty) &&
            request.PermissionIds is { Count: > 0 })
        {
            return Result<RoleDto>.Failure(ServiceError.Conflict(
                "ROLE_PERMISSION_PROTECTED",
                "Permission assignment is not allowed",
                "The Employee role cannot be granted support, report or audit permissions."));
        }

        var requestedIds = new List<long>();
        foreach (var permissionId in request.PermissionIds ?? [])
        {
            if (!long.TryParse(permissionId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            {
                return Result<RoleDto>.Failure(FieldValidation(
                    "permissionIds",
                    "Permission IDs must be positive numeric identifiers."));
            }

            if (!requestedIds.Contains(parsed))
            {
                requestedIds.Add(parsed);
            }
        }

        var permissions = await dbContext.Permissions
            .Where(permission => requestedIds.Contains(permission.PermissionId))
            .ToListAsync(cancellationToken);

        if (permissions.Count != requestedIds.Count)
        {
            return Result<RoleDto>.Failure(FieldValidation(
                "permissionIds",
                "One or more permissions do not exist."));
        }

        var permissionCodes = await dbContext.Permissions
            .AsNoTracking()
            .ToDictionaryAsync(
                permission => permission.PermissionId,
                permission => permission.Code,
                cancellationToken);

        var existing = await dbContext.RolePermissions
            .Where(rolePermission => rolePermission.RoleId == roleId)
            .ToListAsync(cancellationToken);

        var existingIds = existing.Select(rolePermission => rolePermission.PermissionId).ToHashSet();
        var toRemove = existing.Where(rolePermission => !requestedIds.Contains(rolePermission.PermissionId)).ToArray();
        var toAdd = requestedIds
            .Where(permissionId => !existingIds.Contains(permissionId))
            .Select(permissionId => new RolePermission
            {
                RoleId = roleId,
                PermissionId = permissionId,
            })
            .ToArray();

        var existingCodes = existing
            .Select(rolePermission => permissionCodes.GetValueOrDefault(rolePermission.PermissionId))
            .Where(code => code is not null)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();
        var newCodes = permissions
            .Select(permission => permission.Code)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        dbContext.RolePermissions.RemoveRange(toRemove);
        dbContext.RolePermissions.AddRange(toAdd);

        AuditWriter.Add(
            dbContext,
            clock,
            actorUserId,
            "Role",
            roleId.ToString(),
            "RolePermissionsUpdated",
            metadata: new
            {
                role = role.Name,
                from = existingCodes,
                to = newCodes,
            },
            traceId: traceId);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var rolePermissions = permissions
            .OrderBy(permission => permission.Code, StringComparer.Ordinal)
            .Select(permission => new PermissionDto(
                permission.PermissionId.ToString(CultureInfo.InvariantCulture),
                permission.Code,
                permission.Description))
            .ToArray();

        return Result<RoleDto>.Success(new RoleDto(role.Id.ToString(), role.Name ?? string.Empty, rolePermissions));
    }

    private static ServiceError FieldValidation(string field, string message) =>
        ServiceError.Validation("One or more fields are invalid.", new Dictionary<string, string[]>
        {
            [field] = [message],
        });
}
