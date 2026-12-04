using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Audit.Api.Features.Shared;
using Audit.Api.Features.VerifyAuditChain;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Audit.Api.Tests.Infrastructure;

/// <summary>The audit API as tests call it: events in through the bus, records out through HTTP.</summary>
internal static class AuditApi
{
    /// <summary>The API's JSON: camelCase, enums as camelCase names.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Hands an event to the audit consumer in process, as Wolverine does for a received message.</summary>
    /// <param name="factory">The API.</param>
    /// <param name="integrationEvent">The event.</param>
    /// <returns>A task that completes when the handler's transaction has committed.</returns>
    public static async Task InvokeAsync(AuditApiFactory factory, IIntegrationEvent integrationEvent)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(integrationEvent, CancellationToken);
    }

    public static async Task<PagedResponse<AuditRecordSummary>> ListAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync($"/api/v1/audit-records{(query.Length > 0 ? "?" + query : string.Empty)}", CancellationToken);
        return await ReadAsync<PagedResponse<AuditRecordSummary>>(response);
    }

    /// <summary>The records of one case, newest first (at most 100).</summary>
    public static async Task<IReadOnlyList<AuditRecordSummary>> OfCaseAsync(HttpClient client, Guid caseId) =>
        (await ListAsync(client, $"caseId={caseId}&pageSize=100")).Items;

    public static async Task<AuditRecordResponse> GetAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/v1/audit-records/{id}", CancellationToken);
        return await ReadAsync<AuditRecordResponse>(response);
    }

    public static async Task<VerifyAuditChainResponse> VerifyAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/audit-records:verify", CancellationToken);
        return await ReadAsync<VerifyAuditChainResponse>(response);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(response);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken)).ShouldNotBeNull();
    }
}
