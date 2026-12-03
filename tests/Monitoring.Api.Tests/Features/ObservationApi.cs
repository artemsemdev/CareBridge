using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Testing.Containers;
using Monitoring.Api.Features.Shared;
using Npgsql;

namespace Monitoring.Api.Tests.Features;

/// <summary>The calls and checks the observation endpoint tests share. Every reading is synthetic.</summary>
internal static class ObservationApi
{
    /// <summary>The JSON options of the API: web defaults and enums as camelCase strings.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>A valid heart rate reading for a case, taken an hour ago, as a request body.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="value">The value, in /min.</param>
    /// <param name="effectiveAt">When it was taken; an hour ago by default.</param>
    /// <param name="code">The LOINC code.</param>
    /// <param name="unit">The unit.</param>
    /// <param name="source">The source.</param>
    /// <returns>The body.</returns>
    public static Dictionary<string, object?> Reading(
        Guid caseId,
        decimal value = 72m,
        DateTimeOffset? effectiveAt = null,
        string code = "8867-4",
        string unit = "/min",
        string source = "manual") => new()
        {
            ["caseId"] = caseId,
            ["code"] = code,
            ["value"] = value,
            ["unit"] = unit,
            ["effectiveAt"] = effectiveAt ?? DateTimeOffset.UtcNow.AddHours(-1),
            ["source"] = source,
        };

    /// <summary>A fresh Idempotency-Key.</summary>
    /// <returns>The key.</returns>
    public static string NewKey() => Guid.NewGuid().ToString("N");

    /// <summary>Sends <c>POST /api/v1/observations</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="body">The request body.</param>
    /// <param name="idempotencyKey">The Idempotency-Key; a fresh one by default, none for an empty string.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? idempotencyKey = null) =>
        SendAsync(client, "/api/v1/observations", body, idempotencyKey);

    /// <summary>Sends <c>POST /api/v1/observations:batch</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="items">The items.</param>
    /// <param name="idempotencyKey">The Idempotency-Key; a fresh one by default, none for an empty string.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> PostBatchAsync(HttpClient client, IEnumerable<object> items, string? idempotencyKey = null) =>
        SendAsync(client, "/api/v1/observations:batch", new { items }, idempotencyKey);

    /// <summary>Records a reading and returns it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="body">The request body.</param>
    /// <returns>The observation.</returns>
    public static async Task<ObservationResponse> RecordAsync(HttpClient client, object body)
    {
        using var response = await PostAsync(client, body);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ReadAsync<ObservationResponse>(response);
    }

    /// <summary>Reads a JSON response body.</summary>
    /// <typeparam name="T">The body type.</typeparam>
    /// <param name="response">The response.</param>
    /// <returns>The body.</returns>
    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
        where T : class =>
        (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken)).ShouldNotBeNull();

    /// <summary>Asserts a problem response and returns its body.</summary>
    /// <param name="response">The response.</param>
    /// <param name="status">The expected status.</param>
    /// <returns>The problem body.</returns>
    public static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, raw);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var body = JsonElement.Parse(raw);
        body.GetProperty("status").GetInt32().ShouldBe((int)status);
        return body;
    }

    /// <summary>Asserts a <c>400</c> validation problem and returns its errors by field.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The messages by field.</returns>
    public static async Task<IReadOnlyDictionary<string, string[]>> ShouldBeValidationProblemAsync(HttpResponseMessage response)
    {
        var body = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        return body.GetProperty("errors").EnumerateObject().ToDictionary(
            property => property.Name,
            property => property.Value.EnumerateArray().Select(message => message.GetString()!).ToArray(),
            StringComparer.Ordinal);
    }

    /// <summary>Counts the stored observations of a case.</summary>
    /// <param name="database">The API's database.</param>
    /// <param name="caseId">The case.</param>
    /// <returns>The count.</returns>
    public static async Task<long> CountAsync(PostgresDatabase database, Guid caseId) =>
        (long)(await ScalarAsync(database, "select count(*) from observations where case_id = @id", caseId))!;

    /// <summary>Runs a scalar query against the API's database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query, with an optional <c>@id</c> parameter.</param>
    /// <param name="id">The value of <c>@id</c>.</param>
    /// <returns>The value.</returns>
    public static async Task<object?> ScalarAsync(PostgresDatabase database, string sql, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        if (id is { } value)
        {
            command.Parameters.AddWithValue("id", value);
        }

        return await command.ExecuteScalarAsync(CancellationToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object body, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        idempotencyKey ??= NewKey();
        if (idempotencyKey.Length > 0)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, CancellationToken);
    }
}
