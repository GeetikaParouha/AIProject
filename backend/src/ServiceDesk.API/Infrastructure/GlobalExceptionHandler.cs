using Microsoft.AspNetCore.Diagnostics;

namespace ServiceDesk.API.Infrastructure;

/// <summary>
/// Converts unexpected exceptions into a safe Problem Details response. Stack traces, SQL errors and
/// request bodies never reach the client; the trace ID and server log carry correlation details.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        logger.LogError(
            exception,
            "Unhandled exception while processing {Method} {Path} with trace {TraceId}",
            httpContext.Request.Method,
            httpContext.Request.Path,
            httpContext.TraceIdentifier);

        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        await ApiProblemWriter.WriteAsync(
            httpContext,
            StatusCodes.Status500InternalServerError,
            "INTERNAL_ERROR",
            "An unexpected error occurred",
            "The request could not be completed.");
        return true;
    }
}
