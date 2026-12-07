namespace Web.Contracts;

public class ApiResult
{
    public bool Ok { get; init; }
    public string? Message { get; init; }
    public Dictionary<string, string[]>? Errors { get; init; }
    public bool NotFound { get; init; }
}

public sealed class ApiResult<T> : ApiResult
{
    public T? Value { get; init; }
}
