using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Containers;
using Coordination.Api.Features.Shared;
using Npgsql;

namespace Coordination.Api.Tests.Features;

/// <summary>The calls and checks the task tests share. Every case, title and user is synthetic.</summary>
internal static class TaskApi
{
    /// <summary>A second care coordinator, for the rules that tell two coordinators apart.</summary>
    public static readonly Persona Casey = new("casey", "Casey", "synthetic-persona-casey", Roles.CareCoordinator, "casey@example.com");

    /// <summary>The JSON options of the API: web defaults and enums as camelCase strings.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>A valid manual task for a case, as a request body.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="priority">The priority.</param>
    /// <param name="dueAt">The due date; none by default.</param>
    /// <param name="title">The title.</param>
    /// <returns>The body.</returns>
    public static Dictionary<string, object?> NewTask(Guid caseId, string priority = "medium", DateTimeOffset? dueAt = null, string? title = "Call the patient") => new()
    {
        ["caseId"] = caseId,
        ["title"] = title,
        ["description"] = "Confirm the follow-up appointment.",
        ["priority"] = priority,
        ["dueAt"] = dueAt,
    };

    /// <summary>A fresh Idempotency-Key.</summary>
    /// <returns>The key.</returns>
    public static string NewKey() => Guid.NewGuid().ToString("N");

    /// <summary>Sends <c>POST /api/v1/tasks</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="body">The body.</param>
    /// <param name="idempotencyKey">The Idempotency-Key; a fresh one by default, none for an empty string.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks") { Content = JsonContent.Create(body) };
        idempotencyKey ??= NewKey();
        if (idempotencyKey.Length > 0)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Creates a task and expects a <c>201</c>.</summary>
    /// <param name="client">A client allowed to write.</param>
    /// <param name="body">The body; a medium task for a new case by default.</param>
    /// <returns>The task.</returns>
    public static async Task<TaskResponse> CreateAsync(HttpClient client, object? body = null)
    {
        using var response = await PostAsync(client, body ?? NewTask(Guid.CreateVersion7()));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ReadAsync<TaskResponse>(response);
    }

    /// <summary>Gets a task and expects a <c>200</c> whose <c>ETag</c> header is the body's <c>etag</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The task.</param>
    /// <returns>The task.</returns>
    public static async Task<TaskResponse> GetAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/v1/tasks/{id}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var task = await ReadAsync<TaskResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(task.Etag);
        return task;
    }

    /// <summary>Lists tasks and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="query">The query string, without <c>?</c>.</param>
    /// <returns>The page.</returns>
    public static async Task<PagedResponse<TaskResponse>> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"/api/v1/tasks?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ReadAsync<PagedResponse<TaskResponse>>(response);
    }

    /// <summary>Sends a task command: <c>POST /api/v1/tasks/{id}:{method}</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The task.</param>
    /// <param name="method">The custom method: start, complete, defer, reopen, cancel or assign.</param>
    /// <param name="ifMatch">The If-Match header; none when <see langword="null"/>.</param>
    /// <param name="body">The body, for assign.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> CommandAsync(HttpClient client, Guid id, string method, string? ifMatch, object? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{id}:{method}");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Runs a command with the task's etag and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="task">The task, as last read.</param>
    /// <param name="method">The custom method.</param>
    /// <param name="body">The body, for assign.</param>
    /// <returns>The changed task.</returns>
    public static async Task<TaskResponse> ChangedAsync(HttpClient client, TaskResponse task, string method, object? body = null)
    {
        using var response = await CommandAsync(client, task.Id, method, task.Etag, body);
        return await ShouldBeChangedAsync(response);
    }

    /// <summary>Assigns a task with its etag and expects a <c>200</c>.</summary>
    /// <param name="client">A client allowed to assign.</param>
    /// <param name="task">The task, as last read.</param>
    /// <param name="assignee">The assignee's subject.</param>
    /// <returns>The task.</returns>
    public static Task<TaskResponse> AssignedAsync(HttpClient client, TaskResponse task, Persona assignee) =>
        ChangedAsync(client, task, "assign", new { assigneeId = assignee.Subject });

    /// <summary>Reads the task of a <c>200</c> command response, whose <c>ETag</c> header is the body's <c>etag</c>.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The task.</returns>
    public static async Task<TaskResponse> ShouldBeChangedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var task = await ReadAsync<TaskResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(task.Etag);
        return task;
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
