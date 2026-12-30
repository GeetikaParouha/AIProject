using Microsoft.AspNetCore.Mvc;
using ServiceDesk.API.Authorization;
using ServiceDesk.Application.Common.Models;

namespace ServiceDesk.API.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected string? TraceId => HttpContext.TraceIdentifier;

    protected Guid? CurrentUserId => User.GetUserId();

    protected IActionResult FromResult<T>(Result<T> result, Func<T, IActionResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result.Value) : Problem(result.Error!);

    protected IActionResult FromResult(Result result, IActionResult onSuccess) =>
        result.IsSuccess ? onSuccess : Problem(result.Error!);

    protected IActionResult Problem(ServiceError error)
    {
        if (error.Errors is { Count: > 0 })
        {
            var validationProblem = new ValidationProblemDetails(error.Errors.ToDictionary(
                pair => pair.Key,
                pair => pair.Value))
            {
                Status = error.Status,
                Title = error.Title,
                Detail = error.Detail,
                Type = "about:blank",
                Instance = HttpContext.Request.Path,
            };
            validationProblem.Extensions["code"] = error.Code;
            validationProblem.Extensions["traceId"] = TraceId;

            return new ObjectResult(validationProblem)
            {
                StatusCode = error.Status,
                ContentTypes = { "application/problem+json" },
            };
        }

        var problem = new ProblemDetails
        {
            Status = error.Status,
            Title = error.Title,
            Detail = error.Detail,
            Type = "about:blank",
            Instance = HttpContext.Request.Path,
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = TraceId;

        return new ObjectResult(problem)
        {
            StatusCode = error.Status,
            ContentTypes = { "application/problem+json" },
        };
    }
}
