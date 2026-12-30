using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Authentication;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Domain.Employees;
using ServiceDesk.Domain.Identity;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    ServiceDeskDbContext dbContext,
    JwtTokenService tokenService,
    JwtOptions options,
    IUserAccessService accessService,
    IAccountEmailSender emailSender,
    IClock clock) : IAuthService
{
    private static readonly ApplicationUser DummyUser = new()
    {
        Id = Guid.Empty,
        UserName = "unknown",
        Email = "unknown@example.invalid",
        SecurityStamp = "dummy",
    };

    private static readonly Lazy<string> DummyPasswordHash = new(
        () => new PasswordHasher<ApplicationUser>().HashPassword(DummyUser, "not-a-real-password-2026"));

    public async Task<Result<AuthSession>> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email.Trim());

        if (user is null)
        {
            // Equalize timing so unknown accounts are not distinguishable from wrong passwords.
            passwordHasher.VerifyHashedPassword(DummyUser, DummyPasswordHash.Value, password);
            return Result<AuthSession>.Failure(InvalidCredentials());
        }

        if (!user.IsActive || await userManager.IsLockedOutAsync(user))
        {
            return Result<AuthSession>.Failure(InvalidCredentials());
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user);
            return Result<AuthSession>.Failure(InvalidCredentials());
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var session = await CreateSessionAsync(user, cancellationToken);
        return session is null
            ? Result<AuthSession>.Failure(InvalidCredentials())
            : Result<AuthSession>.Success(session);
    }

    public async Task<Result<AuthSession>> RefreshAsync(
        string refreshToken,
        string? traceId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        var now = clock.UtcNow;
        var tokenHash = SecurityTokens.Hash(refreshToken);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var existing = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

        if (existing is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        var user = await userManager.FindByIdAsync(existing.UserId.ToString());

        if (user is null || !user.IsActive)
        {
            if (user is not null)
            {
                await RevokeFamilyAsync(existing.FamilyId, now, "Account inactive", cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        if (existing.RevokedAtUtc is not null)
        {
            // A rotated token was replayed: revoke the whole family and record the security event.
            await RevokeFamilyAsync(existing.FamilyId, now, "Refresh token reuse detected", cancellationToken);
            AuditWriter.Add(
                dbContext,
                clock,
                user.Id,
                "User",
                user.Id.ToString(),
                "RefreshTokenReuseDetected",
                metadata: new { familyId = existing.FamilyId.ToString() },
                traceId: traceId,
                actorKind: AuditLog.ActorKindSystem);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        if (existing.ExpiresAtUtc <= now)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        var newRefreshToken = SecurityTokens.CreateRefreshToken();
        var newTokenId = Guid.NewGuid();

        // Claim the old token first; the replacement link can only be written after the new row
        // exists because RefreshTokens.ReplacedByTokenId is a self-referencing foreign key.
        var rotated = await dbContext.RefreshTokens
            .Where(token => token.TokenId == existing.TokenId &&
                            token.RevokedAtUtc == null &&
                            token.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAtUtc, now)
                    .SetProperty(token => token.RevokedReason, "Rotated"),
                cancellationToken);

        if (rotated != 1)
        {
            // Lost a rotation race: treat it as reuse so a stolen token cannot win the family.
            await RevokeFamilyAsync(existing.FamilyId, now, "Refresh token reuse detected", cancellationToken);
            AuditWriter.Add(
                dbContext,
                clock,
                user.Id,
                "User",
                user.Id.ToString(),
                "RefreshTokenReuseDetected",
                metadata: new { familyId = existing.FamilyId.ToString() },
                traceId: traceId,
                actorKind: AuditLog.ActorKindSystem);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        var expiresAtUtc = now.AddDays(options.RefreshDays);
        dbContext.RefreshTokens.Add(new RefreshToken
        {
            TokenId = newTokenId,
            UserId = user.Id,
            TokenHash = SecurityTokens.Hash(newRefreshToken),
            FamilyId = existing.FamilyId,
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAtUtc,
        });

        var session = await BuildSessionAsync(user, newRefreshToken, expiresAtUtc, cancellationToken);

        if (session is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result<AuthSession>.Failure(InvalidRefreshToken());
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await dbContext.RefreshTokens
            .Where(token => token.TokenId == existing.TokenId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.ReplacedByTokenId, newTokenId),
                cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result<AuthSession>.Success(session);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var tokenHash = SecurityTokens.Hash(refreshToken);
        var now = clock.UtcNow;

        var existing = await dbContext.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

        if (existing is null)
        {
            return;
        }

        await RevokeFamilyAsync(existing.FamilyId, now, "Logout", cancellationToken);
    }

    public async Task ForgotPasswordAsync(string email, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email.Trim());

        if (user is null || !user.IsActive)
        {
            return;
        }

        var profile = await dbContext.EmployeeProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == user.Id, cancellationToken);

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        await emailSender.SendPasswordResetAsync(
            new AccountPasswordReset(
                user.Id,
                user.Email ?? string.Empty,
                profile?.FullName ?? user.Email ?? string.Empty,
                token),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result> ResetPasswordAsync(
        ResetPasswordRequest request,
        string? traceId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(request.UserId, out var userId))
        {
            return Result.Failure(InvalidResetToken());
        }

        var user = await userManager.FindByIdAsync(userId.ToString());

        if (user is null || !user.IsActive)
        {
            return Result.Failure(InvalidResetToken());
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var resetResult = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);

        if (!resetResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(MapPasswordOrTokenFailure(resetResult));
        }

        var now = clock.UtcNow;
        await userManager.ResetAccessFailedCountAsync(user);
        await userManager.SetLockoutEndDateAsync(user, null);
        user.SecurityVersion += 1;
        user.UpdatedAtUtc = now;
        await RevokeAllUserTokensAsync(user.Id, now, "Password reset", cancellationToken);

        AuditWriter.Add(
            dbContext,
            clock,
            user.Id,
            "User",
            user.Id.ToString(),
            "PasswordReset",
            metadata: new { reason = "Password reset link redeemed" },
            traceId: traceId);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string? traceId,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());

        if (user is null || !user.IsActive)
        {
            return Result.Failure(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var changeResult = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);

        if (!changeResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(MapPasswordChangeFailure(changeResult));
        }

        var now = clock.UtcNow;
        user.SecurityVersion += 1;
        user.UpdatedAtUtc = now;
        await RevokeAllUserTokensAsync(user.Id, now, "Password changed", cancellationToken);

        AuditWriter.Add(
            dbContext,
            clock,
            user.Id,
            "User",
            user.Id.ToString(),
            "PasswordChanged",
            metadata: new { reason = "User changed password" },
            traceId: traceId);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<AuthenticatedUserDto>> GetMeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            return Result<AuthenticatedUserDto>.Failure(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."));
        }

        var dto = await BuildUserDtoAsync(user, cancellationToken);

        return dto is null
            ? Result<AuthenticatedUserDto>.Failure(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."))
            : Result<AuthenticatedUserDto>.Success(dto);
    }

    private async Task<AuthSession?> CreateSessionAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var refreshToken = SecurityTokens.CreateRefreshToken();
        var tokenId = Guid.NewGuid();
        var familyId = Guid.NewGuid();
        var expiresAtUtc = now.AddDays(options.RefreshDays);

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            TokenId = tokenId,
            UserId = user.Id,
            TokenHash = SecurityTokens.Hash(refreshToken),
            FamilyId = familyId,
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAtUtc,
        });

        var session = await BuildSessionAsync(user, refreshToken, expiresAtUtc, cancellationToken);

        if (session is null)
        {
            dbContext.ChangeTracker.Clear();
            return null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return session;
    }

    private async Task<AuthSession?> BuildSessionAsync(
        ApplicationUser user,
        string refreshToken,
        DateTime refreshExpiresAtUtc,
        CancellationToken cancellationToken)
    {
        var dto = await BuildUserDtoAsync(user, cancellationToken);

        if (dto is null)
        {
            return null;
        }

        var accessToken = tokenService.CreateAccessToken(
            user,
            dto.FullName,
            dto.Roles,
            dto.Permissions,
            long.Parse(dto.EmployeeId, CultureInfo.InvariantCulture));

        return new AuthSession(
            accessToken.Token,
            accessToken.ExpiresInSeconds,
            refreshToken,
            refreshExpiresAtUtc,
            dto);
    }

    private async Task<AuthenticatedUserDto?> BuildUserDtoAsync(
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var access = await accessService.GetAccessAsync(user.Id, cancellationToken);
        var profile = await dbContext.EmployeeProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == user.Id, cancellationToken);

        if (access is null || !access.IsActive || access.EmployeeId is null || profile is null)
        {
            return null;
        }

        return new AuthenticatedUserDto(
            user.Id.ToString(),
            user.Email ?? string.Empty,
            profile.FullName,
            access.EmployeeId.Value.ToString(CultureInfo.InvariantCulture),
            access.Roles,
            access.Permissions,
            [],
            []);
    }

    private Task<int> RevokeFamilyAsync(
        Guid familyId,
        DateTime now,
        string reason,
        CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(token => token.FamilyId == familyId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAtUtc, now)
                    .SetProperty(token => token.RevokedReason, reason),
                cancellationToken);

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

    private static ServiceError InvalidCredentials() =>
        ServiceError.Unauthorized(
            "AUTH_INVALID_CREDENTIALS",
            "Invalid email or password",
            "The email or password is incorrect.");

    private static ServiceError InvalidRefreshToken() =>
        ServiceError.Unauthorized(
            "AUTH_INVALID_REFRESH_TOKEN",
            "Session is no longer valid",
            "Sign in again to continue.");

    private static ServiceError InvalidResetToken() =>
        new(
            400,
            "AUTH_INVALID_RESET_TOKEN",
            "Invalid or expired password reset link",
            "Request a new password reset link and try again.");

    private static ServiceError MapPasswordOrTokenFailure(IdentityResult result)
    {
        var passwordErrors = result.Errors
            .Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
            .ToArray();

        if (passwordErrors.Length > 0)
        {
            var fields = passwordErrors
                .GroupBy(_ => "newPassword", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(error => error.Description).ToArray(),
                    StringComparer.OrdinalIgnoreCase);

            return ServiceError.Validation("The new password does not meet the security policy.", fields);
        }

        return InvalidResetToken();
    }

    private static ServiceError MapPasswordChangeFailure(IdentityResult result)
    {
        if (result.Errors.Any(error => string.Equals(error.Code, "PasswordMismatch", StringComparison.Ordinal)))
        {
            return new ServiceError(
                400,
                "AUTH_INVALID_CURRENT_PASSWORD",
                "Current password is incorrect",
                "The current password is incorrect.");
        }

        var passwordErrors = result.Errors
            .Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
            .ToArray();

        if (passwordErrors.Length > 0)
        {
            var fields = passwordErrors
                .GroupBy(_ => "newPassword", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(error => error.Description).ToArray(),
                    StringComparer.OrdinalIgnoreCase);

            return ServiceError.Validation("The new password does not meet the security policy.", fields);
        }

        return ServiceError.Validation("The password could not be changed.");
    }
}
