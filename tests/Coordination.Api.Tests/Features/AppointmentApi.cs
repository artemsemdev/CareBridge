using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Containers;
using Coordination.Api.Features.Shared;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// The calls and checks the appointment tests share; the JSON options, problem checks and database queries are
/// <see cref="TaskApi"/>'s. Every case, location and user is synthetic.
/// </summary>
internal static class AppointmentApi
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>The start of the test appointments by default: two days from now, on the minute, so it can be booked.</summary>
    public static DateTimeOffset InTwoDays => new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(2).AddHours(14);

    /// <summary>A valid appointment for a case, as a request body.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="scheduledAt">The start; <see cref="InTwoDays"/> by default.</param>
    /// <param name="type">The type.</param>
    /// <param name="milestoneId">The milestone it fulfils; none by default.</param>
    /// <returns>The body.</returns>
    public static Dictionary<string, object?> NewAppointment(Guid caseId, DateTimeOffset? scheduledAt = null, string type = "followUp", Guid? milestoneId = null) => new()
    {
        ["caseId"] = caseId,
        ["type"] = type,
        ["scheduledAt"] = scheduledAt ?? InTwoDays,
        ["durationMinutes"] = 30,
        ["location"] = "Synthetic Clinic, room 3",
        ["milestoneId"] = milestoneId,
    };

    /// <summary>Sends <c>POST /api/v1/appointments</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="body">The body.</param>
    /// <param name="idempotencyKey">The Idempotency-Key; a fresh one by default, none for an empty string.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/appointments") { Content = JsonContent.Create(body) };
        idempotencyKey ??= TaskApi.NewKey();
        if (idempotencyKey.Length > 0)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Sends a raw JSON body to <c>POST /api/v1/appointments</c> with a fresh Idempotency-Key.</summary>
    /// <param name="client">The client.</param>
    /// <param name="json">The body.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/appointments")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", TaskApi.NewKey());
        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Proposes an appointment and expects a <c>201</c>.</summary>
    /// <param name="client">A client allowed to write.</param>
    /// <param name="body">The body; a follow-up for a new case by default.</param>
    /// <returns>The appointment.</returns>
    public static async Task<AppointmentResponse> CreateAsync(HttpClient client, object? body = null)
    {
        using var response = await PostAsync(client, body ?? NewAppointment(Guid.CreateVersion7()));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await TaskApi.ReadAsync<AppointmentResponse>(response);
    }

    /// <summary>Gets an appointment and expects a <c>200</c> whose <c>ETag</c> header is the body's <c>etag</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The appointment.</param>
    /// <returns>The appointment.</returns>
    public static async Task<AppointmentResponse> GetAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/v1/appointments/{id}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var appointment = await TaskApi.ReadAsync<AppointmentResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(appointment.Etag);
        return appointment;
    }

    /// <summary>Lists appointments and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="query">The query string, without <c>?</c>.</param>
    /// <returns>The page.</returns>
    public static async Task<PagedResponse<AppointmentResponse>> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"/api/v1/appointments?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await TaskApi.ReadAsync<PagedResponse<AppointmentResponse>>(response);
    }

    /// <summary>Sends a lifecycle command: <c>POST /api/v1/appointments/{id}:{method}</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The appointment.</param>
    /// <param name="method">The custom method: book, complete, cancel or markNoShow.</param>
    /// <param name="ifMatch">The If-Match header; none when <see langword="null"/>.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> CommandAsync(HttpClient client, Guid id, string method, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/appointments/{id}:{method}");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    /// <summary>Runs a command with the appointment's etag and expects a <c>200</c> whose <c>ETag</c> header is the body's.</summary>
    /// <param name="client">The client.</param>
    /// <param name="appointment">The appointment, as last read.</param>
    /// <param name="method">The custom method.</param>
    /// <returns>The changed appointment.</returns>
    public static async Task<AppointmentResponse> ChangedAsync(HttpClient client, AppointmentResponse appointment, string method)
    {
        using var response = await CommandAsync(client, appointment.Id, method, appointment.Etag);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var changed = await TaskApi.ReadAsync<AppointmentResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(changed.Etag);
        return changed;
    }

    /// <summary>Gets when the missed-appointment check of an appointment is scheduled, from Wolverine's durable inbox.</summary>
    /// <param name="database">The API's database.</param>
    /// <param name="appointmentId">The appointment.</param>
    /// <returns>The execution time of its scheduled check, or <see langword="null"/> when there is none.</returns>
    public static async Task<DateTimeOffset?> ScheduledCheckAsync(PostgresDatabase database, Guid appointmentId) =>
        await TaskApi.ScalarAsync(
            database,
            "select execution_time from wolverine.wolverine_incoming_envelopes "
            + "where status = 'Scheduled' and position(convert_to(@id::text, 'UTF8') in body) > 0",
            appointmentId) switch
        {
            DateTime at => new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)),
            DateTimeOffset at => at,
            _ => null,
        };
}
