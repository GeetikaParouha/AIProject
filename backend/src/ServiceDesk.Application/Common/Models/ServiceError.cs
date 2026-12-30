namespace ServiceDesk.Application.Common.Models;

public sealed record ServiceError(
    int Status,
    string Code,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public static ServiceError Validation(string detail, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new(400, "VALIDATION_FAILED", "One or more validation errors occurred.", detail, errors);

    public static ServiceError Unauthorized(string code, string title, string detail) =>
        new(401, code, title, detail);

    public static ServiceError Forbidden(string code, string title, string detail) =>
        new(403, code, title, detail);

    public static ServiceError NotFound(string code, string title, string detail) =>
        new(404, code, title, detail);

    public static ServiceError Conflict(string code, string title, string detail) =>
        new(409, code, title, detail);
}
