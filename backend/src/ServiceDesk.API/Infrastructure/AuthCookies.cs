using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using ServiceDesk.Application.Features.Authentication;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.API.Infrastructure;

public static class AuthCookies
{
    public const string RefreshCookieName = "sd_refresh";
    public const string CsrfCookieName = "sd_csrf";
    public const string CsrfHeaderName = "X-CSRF-Token";

    private const string RefreshPath = "/api/v1/auth";
    private const string CsrfPath = "/";

    public static string CreateCsrfToken() =>
        WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static void SetSessionCookies(HttpResponse response, AuthSession session, string csrfToken)
    {
        response.Cookies.Append(
            RefreshCookieName,
            session.RefreshToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = RefreshPath,
                Expires = new DateTimeOffset(session.RefreshExpiresAtUtc, TimeSpan.Zero),
                IsEssential = true,
            });

        response.Cookies.Append(
            CsrfCookieName,
            csrfToken,
            new CookieOptions
            {
                HttpOnly = false,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = CsrfPath,
                Expires = new DateTimeOffset(session.RefreshExpiresAtUtc, TimeSpan.Zero),
                IsEssential = true,
            });
    }

    public static void ClearSessionCookies(HttpResponse response)
    {
        response.Cookies.Delete(
            RefreshCookieName,
            new CookieOptions
            {
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = RefreshPath,
            });

        response.Cookies.Delete(
            CsrfCookieName,
            new CookieOptions
            {
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = CsrfPath,
            });
    }

    public static bool HasValidOrigin(HttpRequest request, JwtOptions options)
    {
        var originHeader = request.Headers.Origin.ToString();

        if (string.IsNullOrWhiteSpace(originHeader) ||
            !Uri.TryCreate(originHeader, UriKind.Absolute, out var requestOrigin))
        {
            return false;
        }

        var normalizedRequestOrigin = requestOrigin.GetLeftPart(UriPartial.Authority);

        foreach (var allowed in options.AllowedOrigins)
        {
            if (Uri.TryCreate(allowed, UriKind.Absolute, out var allowedUri) &&
                string.Equals(
                    allowedUri.GetLeftPart(UriPartial.Authority),
                    normalizedRequestOrigin,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasValidCsrfToken(HttpRequest request)
    {
        var cookieValue = request.Cookies[CsrfCookieName];
        var headerValue = request.Headers[CsrfHeaderName].ToString();

        if (string.IsNullOrEmpty(cookieValue) || string.IsNullOrEmpty(headerValue))
        {
            return false;
        }

        var cookieBytes = Encoding.UTF8.GetBytes(cookieValue);
        var headerBytes = Encoding.UTF8.GetBytes(headerValue);

        return cookieBytes.Length == headerBytes.Length &&
               CryptographicOperations.FixedTimeEquals(cookieBytes, headerBytes);
    }
}
