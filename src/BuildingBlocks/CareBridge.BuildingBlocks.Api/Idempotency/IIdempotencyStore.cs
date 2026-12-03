namespace CareBridge.BuildingBlocks.Api.Idempotency;

/// <summary>
/// Stores <c>Idempotency-Key</c> reservations and the responses they produced. The default is
/// <see cref="InMemoryIdempotencyStore"/> (one process). A context that runs more than one replica replaces it with a
/// shared store, for example a PostgreSQL table from the data building block (#38), by registering its own
/// <see cref="IIdempotencyStore"/> after <c>AddCareBridgeApi()</c>.
/// </summary>
/// <remarks>
/// <see cref="TryReserveAsync"/> must be atomic across every replica that shares the store (for example
/// <c>INSERT ... ON CONFLICT DO NOTHING</c>); everything else may be a plain read or write.
/// </remarks>
public interface IIdempotencyStore
{
    /// <summary>Gets the record for <paramref name="key"/>, or <see langword="null"/> when there is none or it expired.</summary>
    /// <param name="key">The store key (scope, route and client key).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    ValueTask<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically reserves <paramref name="key"/> for a request with <paramref name="fingerprint"/>, unless an
    /// unexpired record already exists.
    /// </summary>
    /// <param name="key">The store key.</param>
    /// <param name="fingerprint">The request fingerprint.</param>
    /// <param name="expiresAt">When the reservation lapses if the request never completes.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when this call made the reservation.</returns>
    ValueTask<bool> TryReserveAsync(string key, string fingerprint, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Stores the response of a reserved request so later requests with the same key replay it.</summary>
    /// <param name="key">The store key.</param>
    /// <param name="fingerprint">The request fingerprint.</param>
    /// <param name="response">The response to replay.</param>
    /// <param name="expiresAt">When the stored response may be deleted.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the response is stored.</returns>
    ValueTask CompleteAsync(
        string key, string fingerprint, IdempotentResponse response, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Removes a reservation whose request failed, so the client can retry with the same key.</summary>
    /// <param name="key">The store key.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the reservation is removed.</returns>
    ValueTask ReleaseAsync(string key, CancellationToken cancellationToken);
}

/// <summary>An <c>Idempotency-Key</c> record: the request fingerprint and, once the request completed, its response.</summary>
/// <param name="Fingerprint">The fingerprint of the first request that used the key.</param>
/// <param name="Response">The stored response, or <see langword="null"/> while the first request is still running.</param>
public sealed record IdempotencyRecord(string Fingerprint, IdempotentResponse? Response);

/// <summary>A stored HTTP response that is replayed for a repeated request.</summary>
/// <param name="StatusCode">The status code.</param>
/// <param name="ContentType">The <c>Content-Type</c> header, if any.</param>
/// <param name="Location">The <c>Location</c> header, if any.</param>
/// <param name="Body">The response body.</param>
/// <param name="ETag">The <c>ETag</c> header, if any: the version of the resource the first request created or changed.</param>
public sealed record IdempotentResponse(int StatusCode, string? ContentType, string? Location, ReadOnlyMemory<byte> Body, string? ETag = null);
