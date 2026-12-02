using System.Net;
using System.Text.Json;

namespace BuildingBlocks.Api.Tests.Infrastructure;

/// <summary>A parsed RFC 9457 problem response, with assertions shared by the component tests.</summary>
internal sealed class Problem
{
    private Problem(HttpResponseMessage response, JsonElement body, string raw)
    {
        Response = response;
        Body = body;
        Raw = raw;
    }

    public HttpResponseMessage Response { get; }

    public JsonElement Body { get; }

    public string Raw { get; }

    public int? Status => Body.TryGetProperty("status", out var value) ? value.GetInt32() : null;

    public string? Title => String("title");

    public string? Detail => String("detail");

    public string? Instance => String("instance");

    public string? TraceId => String("traceId");

    public IReadOnlyDictionary<string, string[]> Errors =>
        Body.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().ToDictionary(
                property => property.Name,
                property => property.Value.EnumerateArray().Select(item => item.GetString()!).ToArray(),
                StringComparer.Ordinal)
            : new Dictionary<string, string[]>(StringComparer.Ordinal);

    /// <summary>
    /// Reads the response as a problem and asserts the CareBridge shape: the status code, the problem+json media
    /// type, a matching <c>status</c> member, a <c>title</c>, the request path as <c>instance</c> and a <c>traceId</c>.
    /// </summary>
    public static async Task<Problem> ReadAsync(HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedInstance)
    {
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expectedStatus, raw);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using var document = JsonDocument.Parse(raw);
        var problem = new Problem(response, document.RootElement.Clone(), raw);

        problem.Status.ShouldBe((int)expectedStatus);
        problem.Title.ShouldNotBeNullOrWhiteSpace();
        problem.Instance.ShouldBe(expectedInstance);
        problem.TraceId.ShouldNotBeNullOrWhiteSpace();
        return problem;
    }

    private string? String(string name) =>
        Body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
