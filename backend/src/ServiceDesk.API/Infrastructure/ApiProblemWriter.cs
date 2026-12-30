using Microsoft.AspNetCore.Mvc;

namespace ServiceDesk.API.Infrastructure;

public static class ApiProblemWriter
{
    public const string ProblemContentType = "application/problem+json; charset=utf-8";

    public static async Task WriteAsync(
        HttpContext context,
        int status,
        string code,
        string title,
        string detail,
        CancellationToken cancellationToken = default)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = status;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Type = "about:blank",
            Instance = context.Request.Path,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: ProblemContentType,
            cancellationToken: cancellationToken == default ? context.RequestAborted : cancellationToken);
    }
}
