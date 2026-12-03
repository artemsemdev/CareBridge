using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;

namespace CareManagement.Api.Tests.Features;

/// <summary>The calls and checks the care-plan endpoint tests share.</summary>
internal static class CarePlanApi
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Sends <c>GET /api/v1/cases/{id}/care-plan</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="caseId">The case id.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> GetAsync(HttpClient client, Guid caseId) =>
        client.GetAsync($"/api/v1/cases/{caseId}/care-plan", CancellationToken);

    /// <summary>Opens a case and reads its care plan with the plan's ETag.</summary>
    /// <param name="client">The client.</param>
    /// <param name="dischargeDate">The discharge date; yesterday by default.</param>
    /// <param name="diagnosis">The primary diagnosis; heart failure by default.</param>
    /// <returns>The case id, the plan and its ETag.</returns>
    public static async Task<(Guid CaseId, CarePlanResponse Plan, EntityTagHeaderValue ETag)> OpenAsync(
        HttpClient client,
        DateOnly? dischargeDate = null,
        string diagnosis = "I50.9")
    {
        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef(), dischargeDate, diagnosis);
        using var response = await GetAsync(client, opened.Id);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (opened.Id, await ReadAsync(response), response.Headers.ETag.ShouldNotBeNull());
    }

    /// <summary>Sends <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="caseId">The case id.</param>
    /// <param name="milestoneId">The milestone id.</param>
    /// <param name="ifMatch">The If-Match value, or <see langword="null"/> to send none.</param>
    /// <param name="body">The request body, or <see langword="null"/> to send none.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client,
        Guid caseId,
        Guid milestoneId,
        EntityTagHeaderValue? ifMatch,
        object? body = null) =>
        SendAsync(client, $"/api/v1/cases/{caseId}/care-plan/milestones/{milestoneId}:complete", ifMatch, body);

    /// <summary>Sends <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="caseId">The case id.</param>
    /// <param name="milestoneId">The milestone id.</param>
    /// <param name="ifMatch">The If-Match value, or <see langword="null"/> to send none.</param>
    /// <param name="body">The request body, or <see langword="null"/> to send none.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> SkipAsync(
        HttpClient client,
        Guid caseId,
        Guid milestoneId,
        EntityTagHeaderValue? ifMatch,
        object? body) =>
        SendAsync(client, $"/api/v1/cases/{caseId}/care-plan/milestones/{milestoneId}:skip", ifMatch, body);

    /// <summary>Asserts a <c>200</c> with a plan and returns the plan and its ETag.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The plan and its ETag.</returns>
    public static async Task<(CarePlanResponse Plan, EntityTagHeaderValue ETag)> ShouldBePlanAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await ReadAsync(response), response.Headers.ETag.ShouldNotBeNull());
    }

    /// <summary>Reads a plan from a response body.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The plan.</returns>
    public static async Task<CarePlanResponse> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<CarePlanResponse>(CaseApi.Json, CancellationToken)).ShouldNotBeNull();

    /// <summary>Reads the current plan of a case.</summary>
    /// <param name="client">The client.</param>
    /// <param name="caseId">The case id.</param>
    /// <returns>The plan and its ETag.</returns>
    public static async Task<(CarePlanResponse Plan, EntityTagHeaderValue ETag)> ReadCurrentAsync(HttpClient client, Guid caseId)
    {
        using var response = await GetAsync(client, caseId);
        return await ShouldBePlanAsync(response);
    }

    /// <summary>Finds a milestone of a plan by its template code.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="code">The milestone code.</param>
    /// <returns>The milestone.</returns>
    public static MilestoneResponse Milestone(this CarePlanResponse plan, string code) =>
        plan.Milestones.Single(milestone => milestone.Code == code);

    /// <summary>Gets the statuses of a plan's milestones by code.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The statuses.</returns>
    public static Dictionary<string, MilestoneStatus> Statuses(this CarePlanResponse plan) =>
        plan.Milestones.ToDictionary(milestone => milestone.Code, milestone => milestone.Status);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, EntityTagHeaderValue? ifMatch, object? body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Content = body switch
        {
            null => null,
            RawJson raw => new StringContent(raw.Text, System.Text.Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body),
        };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(ifMatch);
        }

        return await client.SendAsync(request, CancellationToken);
    }
}
