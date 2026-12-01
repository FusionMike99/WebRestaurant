namespace WebApplicationRestaurant.Application.Common;

public enum ResultStatus
{
    Ok,
    NotFound,
    ValidationError,
    Forbidden,
    Conflict
}

public class Result
{
    public ResultStatus Status { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsSuccess => Status == ResultStatus.Ok;

    protected Result(ResultStatus status, IReadOnlyList<string>? errors = null)
    {
        Status = status;
        Errors = errors ?? [];
    }

    public static Result Ok() => new(ResultStatus.Ok);
    public static Result NotFound(string? error = null) =>
        new(ResultStatus.NotFound, error is null ? [] : [error]);
    public static Result ValidationError(params string[] errors) =>
        new(ResultStatus.ValidationError, errors);
    public static Result ValidationError(IEnumerable<string> errors) =>
        new(ResultStatus.ValidationError, errors.ToList());
    public static Result Forbidden(string? error = null) =>
        new(ResultStatus.Forbidden, error is null ? [] : [error]);
    public static Result Conflict(string error) =>
        new(ResultStatus.Conflict, [error]);
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    private Result(ResultStatus status, T? value = default, IReadOnlyList<string>? errors = null)
        : base(status, errors)
    {
        Value = value;
    }

    public static Result<T> Ok(T value) => new(ResultStatus.Ok, value);
    public new static Result<T> NotFound(string? error = null) =>
        new(ResultStatus.NotFound, default, error is null ? [] : [error]);
    public new static Result<T> ValidationError(params string[] errors) =>
        new(ResultStatus.ValidationError, default, errors);
    public new static Result<T> ValidationError(IEnumerable<string> errors) =>
        new(ResultStatus.ValidationError, default, errors.ToList());
    public new static Result<T> Forbidden(string? error = null) =>
        new(ResultStatus.Forbidden, default, error is null ? [] : [error]);
    public new static Result<T> Conflict(string error) =>
        new(ResultStatus.Conflict, default, [error]);
}

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize));
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;
}

public static class PaginationHelper
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static (int Page, int PageSize) Normalize(int page, int pageSize) =>
        (Math.Max(1, page), Math.Clamp(pageSize <= 0 ? DefaultPageSize : pageSize, 1, MaxPageSize));
}

public static class CollectionSyncHelper
{
    public static void SyncManyToMany<TEntity, TKey>(
        List<TEntity> currentItems,
        IEnumerable<TEntity> desiredItems,
        Func<TEntity, TKey> keySelector)
        where TKey : notnull
    {
        var desiredList = desiredItems.ToList();
        var desiredKeys = desiredList.Select(keySelector).ToHashSet();
        var currentKeys = currentItems.Select(keySelector).ToHashSet();

        currentItems.RemoveAll(item => !desiredKeys.Contains(keySelector(item)));

        foreach (var item in desiredList)
        {
            if (currentKeys.Add(keySelector(item)))
            {
                currentItems.Add(item);
            }
        }
    }
}
