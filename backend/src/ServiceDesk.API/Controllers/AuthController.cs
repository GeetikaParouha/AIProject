using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServiceDesk.API.Infrastructure;
using ServiceDesk.Application.Common.Models;
using ServiceDesk.Application.Features.Authentication;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.API.Controllers;

[Route("api/v1/auth")]
public sealed class AuthController(IAuthService authService, JwtOptions jwtOptions) : ApiControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.LoginAsync(request.Email, request.Password, cancellationToken);

        if (!result.IsSuccess)
        {
            return Problem(result.Error!);
        }

        var csrfToken = AuthCookies.CreateCsrfToken();
        AuthCookies.SetSessionCookies(Response, result.Value, csrfToken);

        return Ok(new LoginResponse(
            result.Value.AccessToken,
            result.Value.ExpiresInSeconds,
            result.Value.User));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!AuthCookies.HasValidOrigin(Request, jwtOptions) || !AuthCookies.HasValidCsrfToken(Request))
        {
            return CsrfFailure();
        }

        var refreshToken = Request.Cookies[AuthCookies.RefreshCookieName];

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            AuthCookies.ClearSessionCookies(Response);
            return Problem(ServiceError.Unauthorized(
                "AUTH_INVALID_REFRESH_TOKEN",
                "Session is no longer valid",
                "Sign in again to continue."));
        }

        var result = await authService.RefreshAsync(refreshToken, TraceId, cancellationToken);

        if (!result.IsSuccess)
        {
            AuthCookies.ClearSessionCookies(Response);
            return Problem(result.Error!);
        }

        var csrfToken = AuthCookies.CreateCsrfToken();
        AuthCookies.SetSessionCookies(Response, result.Value, csrfToken);

        return Ok(new LoginResponse(
            result.Value.AccessToken,
            result.Value.ExpiresInSeconds,
            result.Value.User));
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!AuthCookies.HasValidOrigin(Request, jwtOptions) || !AuthCookies.HasValidCsrfToken(Request))
        {
            return CsrfFailure();
        }

        var refreshToken = Request.Cookies[AuthCookies.RefreshCookieName];
        await authService.LogoutAsync(refreshToken, cancellationToken);
        AuthCookies.ClearSessionCookies(Response);
        return NoContent();
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        await authService.ForgotPasswordAsync(request.Email, cancellationToken);

        return Accepted(new ForgotPasswordResponse(
            "If an account exists for that email, password reset instructions have been sent."));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ResetPasswordAsync(request, TraceId, cancellationToken);
        return FromResult(result, NoContent());
    }

    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        var userId = CurrentUserId;
        if (userId is null)
        {
            return Problem(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."));
        }

        var result = await authService.ChangePasswordAsync(userId.Value, request, TraceId, cancellationToken);

        if (!result.IsSuccess)
        {
            return Problem(result.Error!);
        }

        // Every refresh token and access token was invalidated by the password change.
        AuthCookies.ClearSessionCookies(Response);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId;
        if (userId is null)
        {
            return Problem(ServiceError.Unauthorized(
                "AUTH_UNAUTHENTICATED",
                "Authentication required",
                "Sign in to continue."));
        }

        var result = await authService.GetMeAsync(userId.Value, cancellationToken);
        return FromResult(result, Ok);
    }

    private IActionResult CsrfFailure() =>
        Problem(ServiceError.Forbidden(
            "AUTH_CSRF_VALIDATION_FAILED",
            "Request verification failed",
            "The request origin or CSRF token is missing or invalid."));
}
