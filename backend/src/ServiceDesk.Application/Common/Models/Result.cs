namespace ServiceDesk.Application.Common.Models;

public sealed class Result
{
    private Result(bool isSuccess, ServiceError? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }

    public ServiceError? Error { get; }

    public static Result Success() => new(true, null);

    public static Result Failure(ServiceError error) => new(false, error);

    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    public static Result<T> Failure<T>(ServiceError error) => Result<T>.Failure(error);
}

public sealed class Result<T>
{
    private Result(bool isSuccess, T? value, ServiceError? error)
    {
        IsSuccess = isSuccess;
        Value = value!;
        Error = error;
    }

    public bool IsSuccess { get; }

    public T Value { get; } = default!;

    public ServiceError? Error { get; }

    public static Result<T> Success(T value) => new(true, value, null);

    public static Result<T> Failure(ServiceError error) => new(false, default, error);
}
