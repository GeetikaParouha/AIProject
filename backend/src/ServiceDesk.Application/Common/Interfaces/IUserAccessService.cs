namespace ServiceDesk.Application.Common.Interfaces;

/// <summary>
/// Current authorization state read from the database. Claims in an access token are never trusted
/// for roles or permissions.
/// </summary>
public interface IUserAccessService
{
    Task<UserAccessSnapshot?> GetAccessAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record UserAccessSnapshot(
    Guid UserId,
    bool IsActive,
    int SecurityVersion,
    long? EmployeeId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);
