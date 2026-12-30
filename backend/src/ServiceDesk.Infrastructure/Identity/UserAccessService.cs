using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

public sealed class UserAccessService(ServiceDeskDbContext dbContext) : IUserAccessService
{
    public async Task<UserAccessSnapshot?> GetAccessAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.IsActive,
                candidate.SecurityVersion,
                EmployeeId = candidate.EmployeeProfile == null
                    ? (long?)null
                    : candidate.EmployeeProfile.EmployeeId,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return null;
        }

        var roles = await (
                from userRole in dbContext.UserRoles
                join role in dbContext.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == userId && role.Name != null
                orderby role.Name
                select role.Name!)
            .ToListAsync(cancellationToken);

        var permissions = await (
                from userRole in dbContext.UserRoles
                join rolePermission in dbContext.RolePermissions on userRole.RoleId equals rolePermission.RoleId
                join permission in dbContext.Permissions on rolePermission.PermissionId equals permission.PermissionId
                where userRole.UserId == userId && permission.IsActive
                orderby permission.Code
                select permission.Code)
            .Distinct()
            .ToListAsync(cancellationToken);

        return new UserAccessSnapshot(
            user.Id,
            user.IsActive,
            user.SecurityVersion,
            user.EmployeeId,
            roles,
            permissions);
    }
}
