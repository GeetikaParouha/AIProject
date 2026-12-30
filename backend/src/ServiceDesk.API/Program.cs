using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using ServiceDesk.API.Authorization;
using ServiceDesk.API.Infrastructure;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Application.Features.Authentication;
using ServiceDesk.Infrastructure;
using ServiceDesk.Infrastructure.Identity;
using ServiceDesk.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var applyMigrationsOnStartup = builder.Configuration.GetValue("Database:ApplyMigrationsOnStartup", false);
var seedEnabled = builder.Configuration.GetValue("Seed:Enabled", false);

if (builder.Environment.IsProduction() && (applyMigrationsOnStartup || seedEnabled))
{
    throw new InvalidOperationException(
        "Database:ApplyMigrationsOnStartup and Seed:Enabled are development/test conveniences and must be disabled in Production.");
}

builder.Services.AddInfrastructure(builder.Configuration);

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Auth configuration is missing.");

builder.Services.AddControllers().AddJsonOptions(options =>
{
    // Keep Unicode readable while escaping HTML-sensitive characters in every JSON response.
    options.JsonSerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
});
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        if (string.IsNullOrWhiteSpace(context.ProblemDetails.Detail))
        {
            context.ProblemDetails.Detail = context.ProblemDetails.Status == StatusCodes.Status400BadRequest
                ? "One or more validation errors occurred."
                : "The request could not be completed.";
        }

        context.ProblemDetails.Extensions.TryAdd("traceId", context.HttpContext.TraceIdentifier);
        context.ProblemDetails.Extensions.TryAdd("code", DefaultCodeFor(context.ProblemDetails.Status));
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuthorizationHandler, CurrentUserAuthorizationHandler>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<ServiceDeskDbContext>("sqlserver", tags: ["ready"]);

builder.Services.AddOpenApi();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "name",
            RoleClaimType = "role",
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userId = context.Principal?.GetUserId();
                var versionValue = context.Principal?.FindFirst("sv")?.Value;

                if (userId is null || !int.TryParse(versionValue, out var tokenSecurityVersion))
                {
                    context.Fail("The access token is missing required claims.");
                    return;
                }

                var accessService = context.HttpContext.RequestServices.GetRequiredService<IUserAccessService>();
                var access = await accessService.GetAccessAsync(userId.Value, context.HttpContext.RequestAborted);

                if (access is null || !access.IsActive || access.SecurityVersion != tokenSecurityVersion)
                {
                    context.Fail("The account is inactive or the session has been invalidated.");
                }
            },
        };
    });

builder.Services.AddAuthorization(AuthorizationPolicies.Configure);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = jwtOptions.RateLimitPermitLimit,
                Window = TimeSpan.FromSeconds(jwtOptions.RateLimitWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await ApiProblemWriter.WriteAsync(
            context.HttpContext,
            StatusCodes.Status429TooManyRequests,
            "RATE_LIMIT_EXCEEDED",
            "Too many requests",
            "Too many requests were sent. Wait and try again.",
            cancellationToken);
    };
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    var status = httpContext.Response.StatusCode;
    var (code, title, detail) = status switch
    {
        401 => ("AUTH_UNAUTHENTICATED", "Authentication required", "Sign in to continue."),
        403 => ("AUTH_FORBIDDEN", "Access denied", "You do not have permission to perform this action."),
        404 => ("NOT_FOUND", "Resource not found", "The requested resource does not exist."),
        405 => ("METHOD_NOT_ALLOWED", "Method not allowed", "The HTTP method is not supported for this endpoint."),
        415 => ("UNSUPPORTED_MEDIA_TYPE", "Unsupported media type", "The request content type is not supported."),
        429 => ("RATE_LIMIT_EXCEEDED", "Too many requests", "Too many requests were sent. Wait and try again."),
        >= 500 => ("INTERNAL_ERROR", "An unexpected error occurred", "The request could not be completed."),
        _ => ("REQUEST_FAILED", "Request failed", "The request could not be completed."),
    };

    await ApiProblemWriter.WriteAsync(httpContext, status, code, title, detail);
});

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers.Append("Referrer-Policy", "no-referrer");

    if (context.Request.Path.StartsWithSegments("/api/v1/auth"))
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
    }

    await next();
});

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    // Liveness only proves the process is serving requests; dependency readiness is separate.
    Predicate = _ => false,
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready"),
});

app.MapControllers();

if (applyMigrationsOnStartup || seedEnabled)
{
    await using var scope = app.Services.CreateAsyncScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync(applyMigrationsOnStartup, seedEnabled);
}

app.Run();

static string DefaultCodeFor(int? status) => status switch
{
    400 => "VALIDATION_FAILED",
    401 => "AUTH_UNAUTHENTICATED",
    403 => "AUTH_FORBIDDEN",
    404 => "NOT_FOUND",
    409 => "CONFLICT",
    429 => "RATE_LIMIT_EXCEEDED",
    >= 500 => "INTERNAL_ERROR",
    _ => "REQUEST_FAILED",
};

public partial class Program;
