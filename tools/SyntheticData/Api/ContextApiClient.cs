using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CareBridge.SyntheticData.Api;

/// <summary>
/// What the three typed API clients share: JSON with the APIs' web defaults and camelCase enums, an
/// <c>Idempotency-Key</c> per create request (kept for every retry of the standard resilience handler, so a retried create
/// is replayed rather than done twice), <c>If-Match</c> for the commands that need it, and an
/// <see cref="ApiException"/> with the status and the problem's text for a refused request.
/// </summary>
/// <param name="httpClient">The typed client, with the API's base address and the token handler.</param>
internal abstract class ContextApiClient(HttpClient httpClient)
{
    /// <summary>The header that makes a create request idempotent.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>The APIs' JSON: web defaults, camelCase enum names.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Sends a request and reads the JSON body of a success.</summary>
    /// <typeparam name="T">The body type.</typeparam>
    /// <param name="method">The method.</param>
    /// <param name="path">The path, relative to the base address.</param>
    /// <param name="body">The request body, or <see langword="null"/>.</param>
    /// <param name="ifMatch">The entity tag for <c>If-Match</c>, or <see langword="null"/>.</param>
    /// <param name="idempotent">Whether to send a fresh <c>Idempotency-Key</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The body and the response's entity tag.</returns>
    /// <exception cref="ApiException">The API refused the request.</exception>
    protected async Task<ApiResult<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        string? ifMatch,
        bool idempotent,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (idempotent)
        {
            // A fresh key per create: the APIs keep their idempotency records in memory, so a key of an earlier run could
            // replay a response for data the reset has since removed.
            request.Headers.Add(IdempotencyKeyHeader, Guid.NewGuid().ToString("N"));
        }

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var problem = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ApiException(method, path, response.StatusCode, problem);
        }

        var value = response.StatusCode == HttpStatusCode.NoContent
            ? default
            : await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken);
        return new ApiResult<T>(value!, response.Headers.ETag?.ToString());
    }
}

/// <summary>A response body and its <c>ETag</c>.</summary>
/// <typeparam name="T">The body type.</typeparam>
/// <param name="Value">The body.</param>
/// <param name="EntityTag">The <c>ETag</c> header, when the API sent one.</param>
internal sealed record ApiResult<T>(T Value, string? EntityTag);

/// <summary>A page of a list endpoint.</summary>
/// <typeparam name="T">The item type.</typeparam>
/// <param name="Items">The items.</param>
/// <param name="NextCursor">The cursor of the next page.</param>
/// <param name="HasMore">Whether there is a next page.</param>
internal sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);

/// <summary>An API refused a request of the generator.</summary>
internal sealed class ApiException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ApiException"/> class.</summary>
    public ApiException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ApiException"/> class.</summary>
    /// <param name="message">The message.</param>
    public ApiException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ApiException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public ApiException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ApiException"/> class.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <param name="status">The status code.</param>
    /// <param name="problem">The problem details the API returned; synthetic data only.</param>
    public ApiException(HttpMethod method, string path, HttpStatusCode status, string problem)
        : base($"{method} {path} returned {(int)status}: {problem}")
    {
        Status = status;
    }

    /// <summary>Gets the status code.</summary>
    public HttpStatusCode? Status { get; }
}
