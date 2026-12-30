using System.Text;

namespace ServiceDesk.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Auth";

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    public int AccessMinutes { get; set; } = 10;

    public int RefreshDays { get; set; } = 7;

    public int LockoutMinutes { get; set; } = 15;

    public int MaxFailedAccessAttempts { get; set; } = 5;

    public string[] AllowedOrigins { get; set; } = [];

    public int RateLimitPermitLimit { get; set; } = 30;

    public int RateLimitWindowSeconds { get; set; } = 60;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Auth:Issuer and Auth:Audience must be configured.");
        }

        if (Encoding.UTF8.GetByteCount(SigningKey) < 32)
        {
            throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes and must be supplied at runtime.");
        }

        if (AccessMinutes is < 1 or > 1440)
        {
            throw new InvalidOperationException("Auth:AccessMinutes must be between 1 and 1440.");
        }

        if (RefreshDays is < 1 or > 90)
        {
            throw new InvalidOperationException("Auth:RefreshDays must be between 1 and 90.");
        }

        if (LockoutMinutes is < 1 or > 1440)
        {
            throw new InvalidOperationException("Auth:LockoutMinutes must be between 1 and 1440.");
        }

        if (MaxFailedAccessAttempts is < 1 or > 20)
        {
            throw new InvalidOperationException("Auth:MaxFailedAccessAttempts must be between 1 and 20.");
        }

        if (AllowedOrigins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            throw new InvalidOperationException("Auth:AllowedOrigins must contain absolute http or https origins.");
        }

        if (RateLimitPermitLimit < 1 || RateLimitWindowSeconds < 1)
        {
            throw new InvalidOperationException("Auth rate limit values must be positive.");
        }
    }
}
