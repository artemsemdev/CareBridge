using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// The calls the alert tests share. Alerts are raised the way production raises them: a synthetic abnormal reading is
/// recorded and the evaluation on the durable local queue turns its hit into an alert.
/// </summary>
internal static class AlertApi
{
    /// <summary>A Critical reading: oxygen saturation of 86 % (below 90 %).</summary>
    public static Dictionary<string, object?> CriticalOxygen(Guid caseId) => ObservationApi.Reading(caseId, 86m, code: "59408-5", unit: "%");

    /// <summary>A High reading: oxygen saturation of 92 % (below 94 %).</summary>
    public static Dictionary<string, object?> HighOxygen(Guid caseId) => ObservationApi.Reading(caseId, 92m, code: "59408-5", unit: "%");

    /// <summary>A High reading: heart rate of 130 /min (above 120).</summary>
    public static Dictionary<string, object?> FastHeartRate(Guid caseId) => ObservationApi.Reading(caseId, 130m);

    /// <summary>A High reading: diastolic blood pressure of 105 mm[Hg] (above 100).</summary>
    public static Dictionary<string, object?> HighDiastolic(Guid caseId) => ObservationApi.Reading(caseId, 105m, code: "8462-4", unit: "mm[Hg]");

    /// <summary>A Medium reading: body temperature of 39 °C (above 38.5).</summary>
    public static Dictionary<string, object?> Fever(Guid caseId) => ObservationApi.Reading(caseId, 39m, code: "8310-5", unit: "Cel");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Records a reading and waits until the case has <paramref name="expectedAlerts"/> alerts.</summary>
    /// <param name="client">A client allowed to record and read.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="reading">The reading.</param>
    /// <param name="expectedAlerts">How many alerts the case has afterwards.</param>
    /// <returns>The case's alerts in triage order.</returns>
    public static async Task<IReadOnlyList<AlertResponse>> RecordAndWaitAsync(HttpClient client, Guid caseId, object reading, int expectedAlerts)
    {
        await ObservationApi.RecordAsync(client, reading);
        return await WaitForAlertsAsync(client, caseId, alerts => alerts.Count >= expectedAlerts, $"the case should have {expectedAlerts} alert(s)");
    }

    /// <summary>Raises one alert for a new case from a reading and returns it.</summary>
    /// <param name="client">A client allowed to record and read.</param>
    /// <param name="reading">Builds the reading for the case.</param>
    /// <returns>The alert.</returns>
    public static async Task<AlertResponse> RaiseAsync(HttpClient client, Func<Guid, object> reading)
    {
        var caseId = Guid.CreateVersion7();
        return (await RecordAndWaitAsync(client, caseId, reading(caseId), 1)).ShouldHaveSingleItem();
    }

    /// <summary>Waits until a case's alerts meet a condition (bounded: 30 seconds).</summary>
    /// <param name="client">A client allowed to read.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="until">The condition.</param>
    /// <param name="because">What the test waits for.</param>
    /// <returns>The alerts that met it.</returns>
    public static Task<IReadOnlyList<AlertResponse>> WaitForAlertsAsync(
        HttpClient client,
        Guid caseId,
        Func<IReadOnlyList<AlertResponse>, bool> until,
        string because) =>
        Eventually.ReturnsAsync(
            async _ => (IReadOnlyList<AlertResponse>)(await ListAsync(client, $"caseId={caseId}&pageSize=100")).Items,
            until,
            TimeSpan.FromSeconds(30),
            because,
            cancellationToken: CancellationToken);

    /// <summary>Lists alerts and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="query">The query string, without <c>?</c>.</param>
    /// <returns>The page.</returns>
    public static async Task<PagedResponse<AlertResponse>> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"/api/v1/alerts?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ObservationApi.ReadAsync<PagedResponse<AlertResponse>>(response);
    }

    /// <summary>Gets an alert and expects a <c>200</c> whose <c>ETag</c> header is the body's <c>etag</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The alert.</param>
    /// <returns>The alert.</returns>
    public static async Task<AlertResponse> GetAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/v1/alerts/{id}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var alert = await ObservationApi.ReadAsync<AlertResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(alert.Etag);
        return alert;
    }

    /// <summary>Sends <c>POST /api/v1/alerts/{id}:acknowledge</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The alert.</param>
    /// <param name="ifMatch">The If-Match header; none when <see langword="null"/>.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> AcknowledgeAsync(HttpClient client, Guid id, string? ifMatch) =>
        SendAsync(client, $"/api/v1/alerts/{id}:acknowledge", body: null, ifMatch);

    /// <summary>Sends <c>POST /api/v1/alerts/{id}:resolve</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="id">The alert.</param>
    /// <param name="ifMatch">The If-Match header; none when <see langword="null"/>.</param>
    /// <param name="note">The note.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> ResolveAsync(HttpClient client, Guid id, string? ifMatch, string? note = "Called the patient; the probe was loose.") =>
        SendAsync(client, $"/api/v1/alerts/{id}:resolve", new { note }, ifMatch);

    /// <summary>Sends <c>POST /api/v1/alerts:batchAcknowledge</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="items">The items.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> BatchAcknowledgeAsync(HttpClient client, IEnumerable<object> items) =>
        SendAsync(client, "/api/v1/alerts:batchAcknowledge", new { items }, ifMatch: null);

    /// <summary>Reads the alert of a <c>200</c> command response, whose <c>ETag</c> header is the body's <c>etag</c>.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The alert.</returns>
    public static async Task<AlertResponse> ShouldBeChangedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var alert = await ObservationApi.ReadAsync<AlertResponse>(response);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(alert.Etag);
        return alert;
    }

    /// <summary>Acknowledges an alert with its etag and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="alert">The alert, as last read.</param>
    /// <returns>The acknowledged alert.</returns>
    public static async Task<AlertResponse> AcknowledgedAsync(HttpClient client, AlertResponse alert)
    {
        using var response = await AcknowledgeAsync(client, alert.Id, alert.Etag);
        return await ShouldBeChangedAsync(response);
    }

    /// <summary>Resolves an alert with its etag and expects a <c>200</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="alert">The alert, as last read.</param>
    /// <returns>The resolved alert.</returns>
    public static async Task<AlertResponse> ResolvedAsync(HttpClient client, AlertResponse alert)
    {
        using var response = await ResolveAsync(client, alert.Id, alert.Etag);
        return await ShouldBeChangedAsync(response);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object? body, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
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
}
