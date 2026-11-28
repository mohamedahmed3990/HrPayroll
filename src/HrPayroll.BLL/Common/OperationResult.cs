namespace HrPayroll.BLL.Common;

/// <summary>
/// Outcome of a service call. Errors are either resource keys (prefix "Err_", localized by the UI)
/// or plain text coming from a library such as ASP.NET Identity.
/// </summary>
public class OperationResult
{
    public List<string> Errors { get; } = new();
    public bool Succeeded => Errors.Count == 0;

    public static OperationResult Ok() => new();

    public static OperationResult Fail(params string[] errors)
    {
        var r = new OperationResult();
        r.Errors.AddRange(errors);
        return r;
    }
}

public class OperationResult<T> : OperationResult
{
    public T? Value { get; init; }

    public static OperationResult<T> Ok(T value) => new() { Value = value };

    public new static OperationResult<T> Fail(params string[] errors)
    {
        var r = new OperationResult<T>();
        r.Errors.AddRange(errors);
        return r;
    }
}
