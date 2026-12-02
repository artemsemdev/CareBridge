namespace CareBridge.BuildingBlocks.Api;

/// <summary>
/// Options for the API building block, bound from the <c>CareBridge:Api</c> configuration section and then
/// from the delegate passed to <see cref="ApiHostingExtensions.AddCareBridgeApi{TBuilder}"/>.
/// </summary>
public sealed class CareBridgeApiOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string SectionName = "CareBridge:Api";

    /// <summary>
    /// Gets or sets the service name shown as the OpenAPI document title. Defaults to the application name
    /// (the host project's assembly name).
    /// </summary>
    public string? ServiceName { get; set; }

    /// <summary>Gets the cursor pagination options.</summary>
    public PaginationOptions Pagination { get; } = new();

    /// <summary>Gets the <c>Idempotency-Key</c> options.</summary>
    public IdempotencyOptions Idempotency { get; } = new();
}

/// <summary>Options for <see cref="Pagination.CursorPaginator"/>.</summary>
public sealed class PaginationOptions
{
    /// <summary>The smallest number of bytes accepted for <see cref="CursorSigningKey"/>.</summary>
    public const int MinimumSigningKeyBytes = 32;

    /// <summary>Gets or sets the page size used when the request has none. Defaults to 25.</summary>
    public int DefaultPageSize { get; set; } = 25;

    /// <summary>Gets or sets the largest page size a client may ask for. Defaults to 100.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// Gets or sets an optional base64-encoded HMAC-SHA256 key (at least 32 bytes) that signs cursors.
    /// When it is not set, cursors are protected with ASP.NET Core Data Protection instead. Never commit a value:
    /// supply it through user secrets, an environment variable (<c>CareBridge__Api__Pagination__CursorSigningKey</c>)
    /// or a secret store.
    /// </summary>
    public string? CursorSigningKey { get; set; }
}

/// <summary>Options for the <c>Idempotency-Key</c> endpoint filter.</summary>
public sealed class IdempotencyOptions
{
    /// <summary>Gets or sets how long a completed response is kept for replay. Defaults to 24 hours.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Gets or sets how long a key stays reserved while its first request is still running. A crashed request
    /// frees the key after this time. Defaults to 1 minute.
    /// </summary>
    public TimeSpan InFlightTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the longest accepted key. Defaults to 255 characters.</summary>
    public int MaxKeyLength { get; set; } = 255;
}
