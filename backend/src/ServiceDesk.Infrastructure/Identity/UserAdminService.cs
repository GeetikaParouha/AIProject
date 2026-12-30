using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Administration.Users;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Domain.Departments;
using ServiceDesk.Domain.Employees;
using ServiceDesk.Domain.Identity;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

public sealed partial class UserAdminService(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    ServiceDeskDbContext dbContext,
    IAccountEmailSender emailSender,
    IClock clock) : IUserAdminService
{
    private static readonly string[] SortFields =
    [
        "createdAtUtc",
        "email",
        "fullName",
        "employeeCode",
        "isActive",
    ];

    public async Task<Result<PagedResult<UserSummaryDto>>> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? sort,
        string? direction,
        CancellationToken cancellationToken)
    {
        if (page < 1)
        {
            return Result<PagedResult<UserSummaryDto>>.Failure(FieldValidation("page", "Page must be 1 or greater."));
        }

        if (pageSize is < 1 or > 100)
        {
            return Result<PagedResult<UserSummaryDto>>.Failure(FieldValidation("pageSize", "Page size must be between 1 and 100."));
        }

        var sortField = string.IsNullOrWhiteSpace(sort) ? "createdAtUtc" : sort.Trim();
        if (!SortFields.Contains(sortField, StringComparer.OrdinalIgnoreCase))
        {
            return Result<PagedResult<UserSummaryDto>>.Failure(FieldValidation(
                "sort",
                "Sort must be one of createdAtUtc, email, fullName, employeeCode or isActive."));
        }

        var sortDirection = string.IsNullOrWhiteSpace(direction) ? "desc" : direction.Trim();
        if (!sortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase) &&
            !sortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase))
        {
            return Result<PagedResult<UserSummaryDto>>.Failure(FieldValidation(
                "direction",
                "Direction must be asc or desc."));
        }

        var query = from user in dbContext.Users.AsNoTracking()
                    join profile in dbContext.EmployeeProfiles.AsNoTracking() on user.Id equals profile.UserId
                    join department in dbContext.Departments.AsNoTracking() on profile.DepartmentId equals department.DepartmentId
                    select new UserRow
                    {
                        UserId = user.Id,
                        Email = user.Email ?? string.Empty,
                        IsActive = user.IsActive,
                        CreatedAtUtc = user.CreatedAtUtc,
                        FullName = profile.FullName,
                        EmployeeCode = profile.EmployeeCode,
                        DepartmentName = department.Name,
                    };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 100)
            {
                return Result<PagedResult<UserSummaryDto>>.Failure(FieldValidation(
                    "search",
                    "Search text must be 100 characters or fewer."));
            }

            query = query.Where(row =>
                row.Email.Contains(term) ||
                row.FullName.Contains(term) ||
                row.EmployeeCode.Contains(term) ||
                row.DepartmentName.Contains(term));
        }

        var totalRecords = await query.CountAsync(cancellationToken);
        var descending = sortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase);
        var ordered = (sortField.ToLowerInvariant(), descending) switch
        {
            ("email", false) => query.OrderBy(row => row.Email),
            ("email", true) => query.OrderByDescending(row => row.Email),
            ("fullname", false) => query.OrderBy(row => row.FullName),
            ("fullname", true) => query.OrderByDescending(row => row.FullName),
            ("employeecode", false) => query.OrderBy(row => row.EmployeeCode),
            ("employeecode", true) => query.OrderByDescending(row => row.EmployeeCode),
            ("isactive", false) => query.OrderBy(row => row.IsActive),
            ("isactive", true) => query.OrderByDescending(row => row.IsActive),
            (_, false) => query.OrderBy(row => row.CreatedAtUtc),
            _ => query.OrderByDescending(row => row.CreatedAtUtc),
        };

        var pageIds = await ordered
            .ThenBy(row => row.UserId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(row => row.UserId)
            .ToListAsync(cancellationToken);

        var summaries = await LoadSummariesAsync(pageIds, cancellationToken);
        var items = pageIds
            .Where(summaries.ContainsKey)
            .Select(userId => summaries[userId])
            .ToArray();
        var totalPages = totalRecords == 0 ? 0 : (int)Math.Ceiling(totalRecords / (double)pageSize);

        return Result<PagedResult<UserSummaryDto>>.Success(
            new PagedResult<UserSummaryDto>(items, page, pageSize, totalRecords, totalPages));
    }

    public async Task<Result<UserSummaryDto>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var summaries = await LoadSummariesAsync([userId], cancellationToken);

        return summaries.TryGetValue(userId, out var summary)
            ? Result<UserSummaryDto>.Success(summary)
            : Result<UserSummaryDto>.Failure(UserNotFound());
    }

    public async Task<Result<UserSummaryDto>> CreateAsync(
        Guid actorUserId,
        string? traceId,
        CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var validationError = ValidateProfileInput(request.FullName, request.EmployeeCode, out var fullName, out var employeeCode)
            ?? ValidateEmail(email);

        if (validationError is not null)
        {
            return Result<UserSummaryDto>.Failure(validationError);
        }

        var departmentResult = await ResolveDepartmentAsync(request.DepartmentId, cancellationToken);
        if (departmentResult.Error is not null)
        {
            return Result<UserSummaryDto>.Failure(departmentResult.Error);
        }

        var rolesResult = await ResolveRolesAsync(request.RoleIds, cancellationToken);
        if (rolesResult.Error is not null)
        {
            return Result<UserSummaryDto>.Failure(rolesResult.Error);
        }

        var department = departmentResult.Department!;
        var roles = rolesResult.Roles!;

        if (await userManager.FindByEmailAsync(email) is not null)
        {
            return Result<UserSummaryDto>.Failure(ServiceError.Conflict(
                "USER_EMAIL_TAKEN",
                "Email already in use",
                "A user with this email already exists."));
        }

        if (await dbContext.EmployeeProfiles.AnyAsync(profile => profile.EmployeeCode == employeeCode, cancellationToken))
        {
            return Result<UserSummaryDto>.Failure(ServiceError.Conflict(
                "EMPLOYEE_CODE_TAKEN",
                "Employee code already in use",
                "An employee with this code already exists."));
        }

        var now = clock.UtcNow;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                IsActive = true,
                SecurityVersion = 1,
                LockoutEnabled = true,
                CreatedAtUtc = now,
            };

            var createResult = await userManager.CreateAsync(user);
            if (!createResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result<UserSummaryDto>.Failure(IdentityValidation("Account could not be created.", createResult));
            }

            var roleNames = roles.Select(role => role.Name!).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            var addRolesResult = await userManager.AddToRolesAsync(user, roleNames);
            if (!addRolesResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result<UserSummaryDto>.Failure(IdentityValidation("Roles could not be assigned.", addRolesResult));
            }

            dbContext.EmployeeProfiles.Add(new EmployeeProfile
            {
                UserId = user.Id,
                FullName = fullName,
                EmployeeCode = employeeCode,
                DepartmentId = department.DepartmentId,
                CreatedAtUtc = now,
                CreatedBy = actorUserId,
            });

            AuditWriter.Add(
                dbContext,
                clock,
                actorUserId,
                "User",
                user.Id.ToString(),
                "UserCreated",
                metadata: new
                {
                    roles = roleNames,
                    departmentId = department.DepartmentId.ToString(CultureInfo.InvariantCulture),
                    employeeCode,
                },
                toState: "Active",
                traceId: traceId);

            var inviteToken = await userManager.GeneratePasswordResetTokenAsync(user);
            await emailSender.SendInvitationAsync(
                new AccountInvitation(user.Id, email, fullName, inviteToken),
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return await GetAsync(user.Id, cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result<UserSummaryDto>.Failure(ServiceError.Conflict(
                "USER_CONFLICT",
                "Account already exists",
                "The email or employee code is already in use."));
        }
    }

    public async Task<Result<UserSummaryDto>> UpdateAsync(
        Guid actorUserId,
        Guid userId,
        string? traceId,
        UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result<UserSummaryDto>.Failure(UserNotFound());
        }

        var validationError = ValidateProfileInput(request.FullName, request.EmployeeCode, out var fullName, out var employeeCode);
        if (validationError is not null)
        {
            return Result<UserSummaryDto>.Failure(validationError);
        }

        var departmentResult = await ResolveDepartmentAsync(request.DepartmentId, cancellationToken);
        if (departmentResult.Error is not null)
        {
            return Result<UserSummaryDto>.Failure(departmentResult.Error);
        }

        var rolesResult = await ResolveRolesAsync(request.RoleIds, cancellationToken);
        if (rolesResult.Error is not null)
        {
            return Result<UserSummaryDto>.Failure(rolesResult.Error);
        }

        var profile = await dbContext.EmployeeProfiles.SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return Result<UserSummaryDto>.Failure(UserNotFound());
        }

        if (await dbContext.EmployeeProfiles.AnyAsync(
                candidate => candidate.EmployeeCode == employeeCode && candidate.UserId != userId,
                cancellationToken))
        {
            return Result<UserSummaryDto>.Failure(ServiceError.Conflict(
                "EMPLOYEE_CODE_TAKEN",
                "Employee code already in use",
                "An employee with this code already exists."));
        }

        var department = departmentResult.Department!;
        var newRoleNames = rolesResult.Roles!
            .Select(role => role.Name!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        var currentRoleNames = (await userManager.GetRolesAsync(user))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var rolesChanged = !currentRoleNames.SequenceEqual(newRoleNames, StringComparer.Ordinal);

        if (rolesChanged &&
            currentRoleNames.Contains(AppRoles.Administrator, StringComparer.Ordinal) &&
            !newRoleNames.Contains(AppRoles.Administrator, StringComparer.Ordinal) &&
            await IsLastActiveAdministratorAsync(userId, cancellationToken))
        {
            return Result<UserSummaryDto>.Failure(LastAdminProtected());
        }

        var now = clock.UtcNow;
        var toRemove = currentRoleNames.Except(newRoleNames, StringComparer.Ordinal).ToArray();
        var toAdd = newRoleNames.Except(currentRoleNames, StringComparer.Ordinal).ToArray();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            if (toRemove.Length > 0)
            {
                var removeResult = await userManager.RemoveFromRolesAsync(user, toRemove);
                if (!removeResult.Succeeded)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Result<UserSummaryDto>.Failure(IdentityValidation("Roles could not be updated.", removeResult));
                }
            }

            if (toAdd.Length > 0)
            {
                var addResult = await userManager.AddToRolesAsync(user, toAdd);
                if (!addResult.Succeeded)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Result<UserSummaryDto>.Failure(IdentityValidation("Roles could not be updated.", addResult));
                }
            }

            profile.FullName = fullName;
            profile.EmployeeCode = employeeCode;
            profile.DepartmentId = department.DepartmentId;
            profile.UpdatedAtUtc = now;
            profile.UpdatedBy = actorUserId;

            user.UpdatedAtUtc = now;
            if (rolesChanged)
            {
                user.SecurityVersion += 1;
                await RevokeAllUserTokensAsync(userId, now, "Roles changed", cancellationToken);
            }

            AuditWriter.Add(
                dbContext,
                clock,
                actorUserId,
                "User",
                userId.ToString(),
                "UserUpdated",
                metadata: new
                {
                    rolesAdded = toAdd,
                    rolesRemoved = toRemove,
                    departmentId = department.DepartmentId.ToString(CultureInfo.InvariantCulture),
                    employeeCode,
                },
                traceId: traceId);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return await GetAsync(userId, cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result<UserSummaryDto>.Failure(ServiceError.Conflict(
                "EMPLOYEE_CODE_TAKEN",
                "Employee code already in use",
                "An employee with this code already exists."));
        }
    }

    public async Task<Result<UserSummaryDto>> SetStatusAsync(
        Guid actorUserId,
        Guid userId,
        bool isActive,
        string? traceId,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result<UserSummaryDto>.Failure(UserNotFound());
        }

        if (user.IsActive == isActive)
        {
            return await GetAsync(userId, cancellationToken);
        }

        if (!isActive && await IsLastActiveAdministratorAsync(userId, cancellationToken))
        {
            return Result<UserSummaryDto>.Failure(LastAdminProtected());
        }

        var now = clock.UtcNow;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        user.IsActive = isActive;
        user.SecurityVersion += 1;
        user.UpdatedAtUtc = now;
        await RevokeAllUserTokensAsync(
            userId,
            now,
            isActive ? "Account reactivated" : "Account deactivated",
            cancellationToken);

        AuditWriter.Add(
            dbContext,
            clock,
            actorUserId,
            "User",
            userId.ToString(),
            isActive ? "UserActivated" : "UserDeactivated",
            metadata: new { reason = isActive ? "Activated by administrator" : "Deactivated by administrator" },
            fromState: isActive ? "Inactive" : "Active",
            toState: isActive ? "Active" : "Inactive",
            traceId: traceId);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    public async Task<Result> RevokeSessionsAsync(
        Guid actorUserId,
        Guid userId,
        string? traceId,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result.Failure(UserNotFound());
        }

        var now = clock.UtcNow;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        user.SecurityVersion += 1;
        user.UpdatedAtUtc = now;
        await RevokeAllUserTokensAsync(userId, now, "Sessions revoked by administrator", cancellationToken);

        AuditWriter.Add(
            dbContext,
            clock,
            actorUserId,
            "User",
            userId.ToString(),
            "UserSessionsRevoked",
            metadata: new { reason = "Revoked by administrator" },
            traceId: traceId);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Dictionary<Guid, UserSummaryDto>> LoadSummariesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var users = await dbContext.Users
            .AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new
            {
                user.Id,
                user.Email,
                user.IsActive,
                user.CreatedAtUtc,
                user.UpdatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var profiles = await (
                from profile in dbContext.EmployeeProfiles.AsNoTracking()
                join department in dbContext.Departments.AsNoTracking()
                    on profile.DepartmentId equals department.DepartmentId
                where userIds.Contains(profile.UserId)
                select new
                {
                    profile.UserId,
                    profile.EmployeeId,
                    profile.EmployeeCode,
                    profile.FullName,
                    DepartmentId = department.DepartmentId,
                    DepartmentCode = department.Code,
                    DepartmentName = department.Name,
                })
            .ToListAsync(cancellationToken);

        var roleRows = await (
                from userRole in dbContext.UserRoles.AsNoTracking()
                join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userIds.Contains(userRole.UserId)
                select new
                {
                    userRole.UserId,
                    RoleId = role.Id,
                    RoleName = role.Name ?? string.Empty,
                })
            .ToListAsync(cancellationToken);

        var profilesByUser = profiles.ToDictionary(profile => profile.UserId);
        var rolesByUser = roleRows
            .GroupBy(row => row.UserId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(row => row.RoleName, StringComparer.Ordinal)
                    .Select(row => new RoleSummaryDto(row.RoleId.ToString(), row.RoleName))
                    .ToArray());

        var result = new Dictionary<Guid, UserSummaryDto>();

        foreach (var user in users)
        {
            if (!profilesByUser.TryGetValue(user.Id, out var profile))
            {
                continue;
            }

            result[user.Id] = new UserSummaryDto(
                user.Id.ToString(),
                user.Email ?? string.Empty,
                profile.FullName,
                profile.EmployeeId.ToString(CultureInfo.InvariantCulture),
                profile.EmployeeCode,
                new DepartmentRefDto(
                    profile.DepartmentId.ToString(CultureInfo.InvariantCulture),
                    profile.DepartmentCode,
                    profile.DepartmentName),
                user.IsActive,
                rolesByUser.GetValueOrDefault(user.Id, []),
                user.CreatedAtUtc,
                user.UpdatedAtUtc);
        }

        return result;
    }

    private async Task<(Department? Department, ServiceError? Error)> ResolveDepartmentAsync(
        string departmentId,
        CancellationToken cancellationToken)
    {
        if (!long.TryParse(departmentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return (null, FieldValidation("departmentId", "Department ID must be a positive numeric identifier."));
        }

        var department = await dbContext.Departments
            .SingleOrDefaultAsync(candidate => candidate.DepartmentId == id, cancellationToken);

        return department is null || !department.IsActive
            ? (null, FieldValidation("departmentId", "Select an active department."))
            : (department, null);
    }

    private async Task<(IReadOnlyList<IdentityRole<Guid>>? Roles, ServiceError? Error)> ResolveRolesAsync(
        IReadOnlyList<string> roleIds,
        CancellationToken cancellationToken)
    {
        if (roleIds is null || roleIds.Count == 0)
        {
            return (null, FieldValidation("roleIds", "Select at least one role."));
        }

        var parsedIds = new List<Guid>();
        foreach (var roleId in roleIds)
        {
            if (!Guid.TryParse(roleId, out var parsed))
            {
                return (null, FieldValidation("roleIds", "One or more role identifiers are invalid."));
            }

            if (!parsedIds.Contains(parsed))
            {
                parsedIds.Add(parsed);
            }
        }

        var roles = await dbContext.Roles
            .Where(role => parsedIds.Contains(role.Id))
            .ToListAsync(cancellationToken);

        if (roles.Count != parsedIds.Count || roles.Any(role => !AppRoles.All.Contains(role.Name ?? string.Empty, StringComparer.Ordinal)))
        {
            return (null, FieldValidation("roleIds", "One or more selected roles do not exist."));
        }

        return (roles.OrderBy(role => role.Name, StringComparer.Ordinal).ToArray(), null);
    }

    private async Task<bool> IsLastActiveAdministratorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var administratorRole = await roleManager.FindByNameAsync(AppRoles.Administrator);
        if (administratorRole is null)
        {
            return false;
        }

        var targetIsActiveAdministrator = await (
                from user in dbContext.Users.AsNoTracking()
                join userRole in dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where user.Id == userId && user.IsActive && userRole.RoleId == administratorRole.Id
                select user.Id)
            .AnyAsync(cancellationToken);

        if (!targetIsActiveAdministrator)
        {
            return false;
        }

        var otherActiveAdministratorExists = await (
                from user in dbContext.Users.AsNoTracking()
                join userRole in dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where user.IsActive && userRole.RoleId == administratorRole.Id && user.Id != userId
                select user.Id)
            .AnyAsync(cancellationToken);

        return !otherActiveAdministratorExists;
    }

    private Task<int> RevokeAllUserTokensAsync(
        Guid userId,
        DateTime now,
        string reason,
        CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAtUtc, now)
                    .SetProperty(token => token.RevokedReason, reason),
                cancellationToken);

    private static ServiceError? ValidateProfileInput(
        string fullNameInput,
        string employeeCodeInput,
        out string fullName,
        out string employeeCode)
    {
        fullName = (fullNameInput ?? string.Empty).Trim();
        employeeCode = (employeeCodeInput ?? string.Empty).Trim();

        if (fullName.Length is < 2 or > 150)
        {
            return FieldValidation("fullName", "Full name must be between 2 and 150 characters.");
        }

        if (employeeCode.Length is < 2 or > 32 || !EmployeeCodePattern().IsMatch(employeeCode))
        {
            return FieldValidation(
                "employeeCode",
                "Employee code must be 2–32 letters, digits, dots, underscores or hyphens, starting with a letter or digit.");
        }

        return null;
    }

    private static ServiceError? ValidateEmail(string email) =>
        string.IsNullOrWhiteSpace(email) || email.Length > 254 || !new EmailAddressAttribute().IsValid(email)
            ? FieldValidation("email", "Enter a valid email address.")
            : null;

    private static ServiceError FieldValidation(string field, string message) =>
        ServiceError.Validation("One or more fields are invalid.", new Dictionary<string, string[]>
        {
            [field] = [message],
        });

    private static ServiceError IdentityValidation(string detail, IdentityResult result)
    {
        var errors = result.Errors
            .GroupBy(error => error.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(error => error.Description).ToArray(),
                StringComparer.OrdinalIgnoreCase);

        return ServiceError.Validation(detail, errors);
    }

    private static ServiceError UserNotFound() =>
        ServiceError.NotFound("USER_NOT_FOUND", "User not found", "The requested user does not exist.");

    private static ServiceError LastAdminProtected() =>
        ServiceError.Conflict(
            "LAST_ADMIN_PROTECTED",
            "At least one active administrator is required",
            "The last active administrator cannot be deactivated or have the Administrator role removed.");

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EmployeeCodePattern();

    private sealed class UserRow
    {
        public Guid UserId { get; init; }

        public string Email { get; init; } = string.Empty;

        public bool IsActive { get; init; }

        public DateTime CreatedAtUtc { get; init; }

        public string FullName { get; init; } = string.Empty;

        public string EmployeeCode { get; init; } = string.Empty;

        public string DepartmentName { get; init; } = string.Empty;
    }
}
