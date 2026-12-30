using System.ComponentModel.DataAnnotations;

namespace ServiceDesk.Application.Features.Authentication;

public sealed record LoginRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(200, MinimumLength = 1)]
    public string Password { get; init; } = string.Empty;
}

public sealed record AuthenticatedUserDto(
    string Id,
    string Email,
    string FullName,
    string EmployeeId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<TeamMembershipDto> Teams,
    IReadOnlyList<TeamMembershipDto> ManagedTeams);

public sealed record TeamMembershipDto(string TeamId, string TeamName, bool IsLead);

public sealed record LoginResponse(string AccessToken, int ExpiresIn, AuthenticatedUserDto User);

public sealed record AuthSession(
    string AccessToken,
    int ExpiresInSeconds,
    string RefreshToken,
    DateTime RefreshExpiresAtUtc,
    AuthenticatedUserDto User);

public sealed record ForgotPasswordRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; init; } = string.Empty;
}

public sealed record ForgotPasswordResponse(string Message);

public sealed record ResetPasswordRequest
{
    [Required, StringLength(64)]
    public string UserId { get; init; } = string.Empty;

    [Required, StringLength(4096)]
    public string Token { get; init; } = string.Empty;

    [Required, StringLength(200)]
    public string NewPassword { get; init; } = string.Empty;
}

public sealed record ChangePasswordRequest
{
    [Required, StringLength(200)]
    public string CurrentPassword { get; init; } = string.Empty;

    [Required, StringLength(200)]
    public string NewPassword { get; init; } = string.Empty;
}

public interface IAuthService
{
    Task<Common.Models.Result<AuthSession>> LoginAsync(string email, string password, CancellationToken cancellationToken);

    Task<Common.Models.Result<AuthSession>> RefreshAsync(
        string refreshToken,
        string? traceId,
        CancellationToken cancellationToken);

    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task ForgotPasswordAsync(string email, CancellationToken cancellationToken);

    Task<Common.Models.Result> ResetPasswordAsync(
        ResetPasswordRequest request,
        string? traceId,
        CancellationToken cancellationToken);

    Task<Common.Models.Result> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string? traceId,
        CancellationToken cancellationToken);

    Task<Common.Models.Result<AuthenticatedUserDto>> GetMeAsync(Guid userId, CancellationToken cancellationToken);
}
