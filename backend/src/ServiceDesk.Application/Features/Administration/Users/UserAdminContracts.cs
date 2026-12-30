using System.ComponentModel.DataAnnotations;
using ServiceDesk.Application.Common.Models;

namespace ServiceDesk.Application.Features.Administration.Users;

public sealed record CreateUserRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(150, MinimumLength = 2)]
    public string FullName { get; init; } = string.Empty;

    [Required, StringLength(32, MinimumLength = 2)]
    [RegularExpression("^[A-Za-z0-9][A-Za-z0-9._-]*$", ErrorMessage = "Employee code may contain letters, digits, dots, underscores and hyphens only.")]
    public string EmployeeCode { get; init; } = string.Empty;

    [Required, StringLength(20, MinimumLength = 1)]
    public string DepartmentId { get; init; } = string.Empty;

    [Required, MinLength(1)]
    public IReadOnlyList<string> RoleIds { get; init; } = [];
}

public sealed record UpdateUserRequest
{
    [Required, StringLength(150, MinimumLength = 2)]
    public string FullName { get; init; } = string.Empty;

    [Required, StringLength(32, MinimumLength = 2)]
    [RegularExpression("^[A-Za-z0-9][A-Za-z0-9._-]*$", ErrorMessage = "Employee code may contain letters, digits, dots, underscores and hyphens only.")]
    public string EmployeeCode { get; init; } = string.Empty;

    [Required, StringLength(20, MinimumLength = 1)]
    public string DepartmentId { get; init; } = string.Empty;

    [Required, MinLength(1)]
    public IReadOnlyList<string> RoleIds { get; init; } = [];
}

public sealed record UpdateUserStatusRequest
{
    [Required]
    public bool? IsActive { get; init; }
}

public sealed record DepartmentRefDto(string Id, string Code, string Name);

public sealed record RoleSummaryDto(string Id, string Name);

public sealed record UserSummaryDto(
    string Id,
    string Email,
    string FullName,
    string EmployeeId,
    string EmployeeCode,
    DepartmentRefDto Department,
    bool IsActive,
    IReadOnlyList<RoleSummaryDto> Roles,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);

public interface IUserAdminService
{
    Task<Result<PagedResult<UserSummaryDto>>> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? sort,
        string? direction,
        CancellationToken cancellationToken);

    Task<Result<UserSummaryDto>> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<UserSummaryDto>> CreateAsync(
        Guid actorUserId,
        string? traceId,
        CreateUserRequest request,
        CancellationToken cancellationToken);

    Task<Result<UserSummaryDto>> UpdateAsync(
        Guid actorUserId,
        Guid userId,
        string? traceId,
        UpdateUserRequest request,
        CancellationToken cancellationToken);

    Task<Result<UserSummaryDto>> SetStatusAsync(
        Guid actorUserId,
        Guid userId,
        bool isActive,
        string? traceId,
        CancellationToken cancellationToken);

    Task<Result> RevokeSessionsAsync(
        Guid actorUserId,
        Guid userId,
        string? traceId,
        CancellationToken cancellationToken);
}
