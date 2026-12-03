using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareManagement.Api.Features.Shared;
using Npgsql;

namespace CareManagement.Api.Tests.Features;

/// <summary>The calls and checks the case endpoint tests share.</summary>
internal static class CaseApi
{
    /// <summary>The JSON options of the API: web defaults and enums as camelCase strings.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Today's date in UTC, the API's clock.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>
    /// A fresh patient reference prefix, <c>PT-</c> and 7 random digits, so a test can list exactly its own cases in the
    /// shared database by filtering on it. Append 1 to 3 digits for a valid reference.
    /// </summary>
    /// <returns>The prefix.</returns>
    public static string NewPatientPrefix() =>
        "PT-" + Random.Shared.Next(1_000_000, 10_000_000).ToString(CultureInfo.InvariantCulture);

    /// <summary>A fresh valid patient reference.</summary>
    /// <returns>The reference.</returns>
    public static string NewPatientRef() => NewPatientPrefix() + "01";

    /// <summary>Sends <c>POST /api/v1/cases</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="body">The request body.</param>
    /// <param name="idempotencyKey">An optional Idempotency-Key.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> PostCaseAsync(HttpClient client, object body, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/cases") { Content = Content(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Opens a case and returns it with its ETag.</summary>
    /// <param name="client">The client.</param>
    /// <param name="patientRef">The patient reference.</param>
    /// <param name="dischargeDate">The discharge date; yesterday by default.</param>
    /// <param name="diagnosis">The primary diagnosis.</param>
    /// <returns>The case and its ETag.</returns>
    public static async Task<(CaseResponse Case, EntityTagHeaderValue ETag)> OpenAsync(
        HttpClient client,
        string patientRef,
        DateOnly? dischargeDate = null,
        string diagnosis = "I50.9")
    {
        using var response = await PostCaseAsync(client, new
        {
            patientRef,
            primaryDiagnosis = diagnosis,
            dischargeDate = dischargeDate ?? Today.AddDays(-1),
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await ReadCaseAsync(response), response.Headers.ETag.ShouldNotBeNull());
    }

    /// <summary>Sends <c>GET /api/v1/cases/{id}</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The case id.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> GetCaseAsync(HttpClient client, Guid id) =>
        client.GetAsync($"/api/v1/cases/{id}", CancellationToken);

    /// <summary>Sends <c>POST /api/v1/cases/{id}:transition</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The case id.</param>
    /// <param name="body">The request body.</param>
    /// <param name="ifMatch">The If-Match value, or <see langword="null"/> to send none.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> TransitionAsync(HttpClient client, Guid id, object body, EntityTagHeaderValue? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cases/{id}:transition") { Content = Content(body) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(ifMatch);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    private static HttpContent Content(object body) => body is RawJson raw
        ? new StringContent(raw.Text, System.Text.Encoding.UTF8, "application/json")
        : JsonContent.Create(body);

    /// <summary>Reads a case from a response body.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The case.</returns>
    public static async Task<CaseResponse> ReadCaseAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<CaseResponse>(Json, CancellationToken)).ShouldNotBeNull();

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

    /// <summary>Asserts a <c>400</c> validation problem and returns the fields it names.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The fields in <c>errors</c>.</returns>
    public static async Task<IReadOnlyList<string>> ShouldBeValidationProblemAsync(HttpResponseMessage response)
    {
        var body = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        return [.. body.GetProperty("errors").EnumerateObject().Select(property => property.Name)];
    }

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
}

/// <summary>A request body sent exactly as written.</summary>
/// <param name="Text">The JSON text.</param>
internal sealed record RawJson(string Text);
