using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ServiceDesk.Application.Common.Interfaces;

namespace ServiceDesk.Infrastructure.Identity;

public sealed record AccessTokenResult(string Token, DateTime ExpiresAtUtc, int ExpiresInSeconds);

public sealed class JwtTokenService(JwtOptions options, IClock clock)
{
    public AccessTokenResult CreateAccessToken(
        ApplicationUser user,
        string fullName,
        IReadOnlyList<string> roles,
        IReadOnlyList<string> permissions,
        long? employeeId)
    {
        var now = clock.UtcNow;
        var expiresAtUtc = now.AddMinutes(options.AccessMinutes);
        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()),
            new("email", user.Email ?? string.Empty),
            new("name", fullName),
            new("sv", user.SecurityVersion.ToString(CultureInfo.InvariantCulture)),
            new("jti", Guid.NewGuid().ToString()),
        };

        if (employeeId is not null)
        {
            claims.Add(new Claim("employee_id", employeeId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        claims.AddRange(roles.Select(role => new Claim("role", role)));
        claims.AddRange(permissions.Select(permission => new Claim("permission", permission)));

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)),
            SecurityAlgorithms.HmacSha256);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = expiresAtUtc,
            SigningCredentials = credentials,
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return new AccessTokenResult(
            token,
            expiresAtUtc,
            (int)Math.Max(1, Math.Ceiling((expiresAtUtc - now).TotalSeconds)));
    }
}
