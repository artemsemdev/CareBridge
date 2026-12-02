namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>One page of a cursor-paginated listing, the response body of every list endpoint.</summary>
/// <typeparam name="T">The item type.</typeparam>
/// <param name="Items">The items on this page, at most the requested page size.</param>
/// <param name="NextCursor">The cursor for the next page, or <see langword="null"/> on the last page.</param>
/// <param name="HasMore">Whether another page exists.</param>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);

/// <summary>
/// A validated page request: where the page starts (<see cref="After"/>) and how many items to fetch.
/// Created by <see cref="CursorPaginator.ParseRequest{TKey}"/>.
/// </summary>
/// <typeparam name="TKey">The cursor key type.</typeparam>
public sealed class PageRequest<TKey>
{
    internal PageRequest(string scope, int pageSize, bool hasCursor, TKey? after)
    {
        Scope = scope;
        PageSize = pageSize;
        HasCursor = hasCursor;
        After = after;
    }

    /// <summary>Gets the listing the cursor belongs to.</summary>
    public string Scope { get; }

    /// <summary>Gets the number of items to return.</summary>
    public int PageSize { get; }

    /// <summary>
    /// Gets the number of items to fetch from the store: one more than <see cref="PageSize"/>, so
    /// <see cref="CursorPaginator.ToPage{TItem, TKey}"/> can tell whether another page exists without a count query.
    /// </summary>
    public int FetchSize => PageSize + 1;

    /// <summary>Gets a value indicating whether the request carried a cursor (otherwise it asks for the first page).</summary>
    public bool HasCursor { get; }

    /// <summary>Gets the key of the last item of the previous page; only meaningful when <see cref="HasCursor"/> is true.</summary>
    public TKey? After { get; }
}
