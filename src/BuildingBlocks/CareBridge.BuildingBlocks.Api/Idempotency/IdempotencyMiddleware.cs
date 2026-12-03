using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Api.Idempotency;

/// <summary>
/// Applies <c>Idempotency-Key</c> semantics to endpoints marked with
/// <see cref="IdempotencyEndpointExtensions.WithIdempotency"/>.
/// </summary>
/// <remarks>
/// This is middleware rather than an endpoint filter on purpose. ASP.NET Core always runs the built-in validation
/// filter before any endpoint filter, so a filter would see a retry only after validation ran again. A retry must
/// replay the stored response even when validation would now fail, for example when an async uniqueness rule
/// became false because the first request succeeded. The middleware runs after routing (so it sees the endpoint's
/// metadata) but before binding, validation and the handler.
/// </remarks>
internal sealed class IdempotencyMiddleware(
    RequestDelegate next,
    IOptions<CareBridgeApiOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>The <see cref="HttpContext.Items"/> key the guard filter checks.</summary>
    public static readonly object HandledMarker = new();

    /// <summary>Handles one request. The store is resolved per request, so a scoped (database-backed) store works.</summary>
    public async Task InvokeAsync(HttpContext httpContext, IIdempotencyStore store)
    {
        var metadata = httpContext.GetEndpoint()?.Metadata.GetMetadata<IdempotencyMetadata>();
        if (metadata is null)
        {
            await next(httpContext);
            return;
        }

        httpContext.Items[HandledMarker] = true;
        var settings = options.Value.Idempotency;

        var headerValues = httpContext.Request.Headers[IdempotencyMetadata.HeaderName];
        if (headerValues.Count == 0)
        {
            if (metadata.Required)
            {
                await InvalidKey($"The {IdempotencyMetadata.HeaderName} header is required for this request.").ExecuteAsync(httpContext);
                return;
            }

            await next(httpContext);
            return;
        }

        var clientKey = headerValues.Count == 1 ? headerValues[0] : null;
        if (!IsValidKey(clientKey, settings.MaxKeyLength))
        {
            await InvalidKey(
                    $"The {IdempotencyMetadata.HeaderName} header must be a single value of 1 to {settings.MaxKeyLength} visible ASCII characters.")
                .ExecuteAsync(httpContext);
            return;
        }

        var cancellationToken = httpContext.RequestAborted;
        var storeKey = StoreKey(httpContext, clientKey);
        var fingerprint = await FingerprintAsync(httpContext.Request, cancellationToken);

        var existing = await store.GetAsync(storeKey, cancellationToken);
        if (existing is null
            && !await store.TryReserveAsync(storeKey, fingerprint, timeProvider.GetUtcNow() + settings.InFlightTimeout, cancellationToken))
        {
            // Another request reserved the key between the read and the reservation.
            existing = await store.GetAsync(storeKey, cancellationToken) ?? new IdempotencyRecord(fingerprint, Response: null);
        }

        if (existing is not null)
        {
            await Replay(existing, fingerprint).ExecuteAsync(httpContext);
            return;
        }

        var response = await RunAndCaptureAsync(httpContext, store, storeKey);
        if (response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            await store.ReleaseAsync(storeKey, CancellationToken.None);
        }
        else
        {
            await store.CompleteAsync(
                storeKey, fingerprint, response, timeProvider.GetUtcNow() + settings.Retention, CancellationToken.None);
        }
    }

    private static IResult Replay(IdempotencyRecord record, string fingerprint)
    {
        if (!string.Equals(record.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return ApiProblems.UnprocessableContent(
                $"The {IdempotencyMetadata.HeaderName} was already used with a different request. Use a new key for a new request.");
        }

        return record.Response is null
            ? ApiProblems.Conflict(
                $"A request with this {IdempotencyMetadata.HeaderName} is still being processed. Retry after it completes.")
            : new ReplayResult(record.Response);
    }

    private static ValidationProblem InvalidKey(string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]>(StringComparer.Ordinal) { [IdempotencyMetadata.HeaderName] = [message] });

    private static bool IsValidKey([NotNullWhen(true)] string? key, int maxLength) =>
        !string.IsNullOrEmpty(key)
        && key.Length <= maxLength
        && key.All(character => character is >= '!' and <= '~');

    /// <summary>
    /// Scopes the client's key to the caller, the HTTP method and the route, so two users (or two endpoints) can use
    /// the same key without seeing each other's responses.
    /// </summary>
    private static string StoreKey(HttpContext httpContext, string clientKey)
    {
        var user = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirstValue("sub") ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty
            : string.Empty;
        var route = (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;

        return string.Join('\n', user, httpContext.Request.Method, route, clientKey);
    }

    /// <summary>
    /// SHA-256 over the method, path, query string and raw body. The body is buffered so the endpoint can still read
    /// it afterwards.
    /// </summary>
    private static async Task<string> FingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{request.Method}\n{request.Path}\n{request.QueryString}\n"));

        request.EnableBuffering();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        request.Body.Position = 0;
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Runs the rest of the pipeline against a buffered body, then copies the body to the client.</summary>
    private async Task<IdempotentResponse> RunAndCaptureAsync(HttpContext httpContext, IIdempotencyStore store, string storeKey)
    {
        var response = httpContext.Response;
        var originalBody = response.Body;
        using var captured = new MemoryStream();
        response.Body = captured;

        try
        {
            await next(httpContext);
        }
        catch
        {
            await store.ReleaseAsync(storeKey, CancellationToken.None);
            throw;
        }
        finally
        {
            response.Body = originalBody;
        }

        var body = captured.ToArray();
        await response.Body.WriteAsync(body, httpContext.RequestAborted);

        var location = response.Headers.Location;
        var etag = response.Headers.ETag;
        return new IdempotentResponse(
            response.StatusCode,
            response.ContentType,
            location.Count > 0 ? location.ToString() : null,
            body,
            etag.Count > 0 ? etag.ToString() : null);
    }

    private sealed class ReplayResult(IdempotentResponse stored) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var response = httpContext.Response;
            response.StatusCode = stored.StatusCode;
            response.Headers[IdempotencyMetadata.ReplayedHeaderName] = "true";

            if (stored.ContentType is not null)
            {
                response.ContentType = stored.ContentType;
            }

            if (stored.Location is not null)
            {
                response.Headers.Location = stored.Location;
            }

            if (stored.ETag is not null)
            {
                response.Headers.ETag = stored.ETag;
            }

            response.ContentLength = stored.Body.Length;
            return response.Body.WriteAsync(stored.Body, httpContext.RequestAborted).AsTask();
        }
    }
}
