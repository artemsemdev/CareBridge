using System.Globalization;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Cursor (keyset) pagination: parses <c>cursor</c> and <c>pageSize</c> from a list request, and turns the
/// <c>pageSize + 1</c> fetched items into a <see cref="PagedResponse{T}"/>.
/// </summary>
/// <example>
/// <code>
/// var page = paginator.ParseRequest&lt;Guid&gt;(cursor, pageSize, scope: "cases");
/// var rows = await db.Cases
///     .Where(c => !page.HasCursor || c.Id.CompareTo(page.After) &gt; 0)
///     .OrderBy(c => c.Id)
///     .Take(page.FetchSize)
///     .ToListAsync(ct);
/// return TypedResults.Ok(paginator.ToPage(rows, page, c => c.Id));
/// </code>
/// </example>
public sealed class CursorPaginator(CursorCodec codec, IOptions<CareBridgeApiOptions> options)
{
    /// <summary>The query parameter that carries the cursor.</summary>
    public const string CursorParameter = "cursor";

    /// <summary>The query parameter that carries the page size.</summary>
    public const string PageSizeParameter = "pageSize";

    /// <summary>Validates the request's cursor and page size.</summary>
    /// <typeparam name="TKey">The key type the listing sorts by.</typeparam>
    /// <param name="cursor">The <c>cursor</c> query value, or <see langword="null"/> for the first page.</param>
    /// <param name="pageSize">The <c>pageSize</c> query value, or <see langword="null"/> for the default.</param>
    /// <param name="scope">The listing, for example <c>cases</c>; a cursor from another listing is rejected.</param>
    /// <returns>The validated request.</returns>
    /// <exception cref="InvalidPageRequestException">The cursor is invalid or the page size is out of range.</exception>
    public PageRequest<TKey> ParseRequest<TKey>(string? cursor, int? pageSize, string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var settings = options.Value.Pagination;
        var size = pageSize ?? settings.DefaultPageSize;
        if (size < 1 || size > settings.MaxPageSize)
        {
            throw new InvalidPageRequestException(
                PageSizeParameter,
                string.Create(CultureInfo.InvariantCulture, $"The page size must be between 1 and {settings.MaxPageSize}."));
        }

        if (cursor is null)
        {
            return new PageRequest<TKey>(scope, size, hasCursor: false, after: default);
        }

        if (!codec.TryDecode<TKey>(cursor, scope, out var after))
        {
            throw new InvalidPageRequestException(CursorParameter, "The cursor is invalid.");
        }

        return new PageRequest<TKey>(scope, size, hasCursor: true, after);
    }

    /// <summary>
    /// Builds the page from the items fetched with <see cref="PageRequest{TKey}.FetchSize"/>: keeps the first
    /// <see cref="PageRequest{TKey}.PageSize"/> items and, when one more was found, encodes the last kept item's key
    /// as the next cursor.
    /// </summary>
    /// <typeparam name="TItem">The item type.</typeparam>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <param name="fetched">The items fetched in key order, at most <see cref="PageRequest{TKey}.FetchSize"/>.</param>
    /// <param name="request">The page request.</param>
    /// <param name="keySelector">Selects the sort key of an item.</param>
    /// <returns>The page.</returns>
    public PagedResponse<TItem> ToPage<TItem, TKey>(
        IReadOnlyList<TItem> fetched,
        PageRequest<TKey> request,
        Func<TItem, TKey> keySelector)
    {
        ArgumentNullException.ThrowIfNull(fetched);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(keySelector);

        var hasMore = fetched.Count > request.PageSize;
        var items = hasMore ? fetched.Take(request.PageSize).ToArray() : fetched;
        var nextCursor = hasMore ? codec.Encode(keySelector(items[^1]), request.Scope) : null;

        return new PagedResponse<TItem>(items, nextCursor, hasMore);
    }
}
