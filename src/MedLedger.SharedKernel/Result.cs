namespace MedLedger.SharedKernel;

public sealed record Error(string Code, string Message, IReadOnlyDictionary<string, object?>? Details = null);

public class Result
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public Error? Error { get; }

    protected Result(bool isSuccess, Error? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public static Result Success() => new(true, null);
    public static Result Failure(string code, string message, IReadOnlyDictionary<string, object?>? details = null)
        => new(false, new Error(code, message, details));
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    private Result(bool isSuccess, T? value, Error? error) : base(isSuccess, error)
        => Value = value;

    public static Result<T> Success(T value) => new(true, value, null);
    public new static Result<T> Failure(string code, string message, IReadOnlyDictionary<string, object?>? details = null)
        => new(false, default, new Error(code, message, details));
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
