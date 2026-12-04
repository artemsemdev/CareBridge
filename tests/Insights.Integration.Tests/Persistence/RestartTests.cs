using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Insights.Integration.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Insights.Integration.Tests.Persistence;

/// <summary>The projections live in PostgreSQL: a fresh host on the same database serves what the previous one built.</summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class RestartTests(InsightsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task FreshHost_OnTheSameDatabase_ServesTheSameProjections()
    {
        var database = await fixture.CreateDatabaseAsync("restart");
        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);
        var events = ContractScenario.Generate(seed: 7, cases: 3, DateTimeOffset.UtcNow);
        var caseId = (Guid)events[0].Event.GetType().GetProperty("CaseId")!.GetValue(events[0].Event)!;

        DashboardSummary first;
        PagedResponse<TimelineEntry> firstTimeline;
        await using (var host = fixture.StartHost(database))
        {
            foreach (var (_, @event) in events)
            {
                await using var scope = host.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(@event, CancellationToken);
            }

            using var cora = fixture.CreateClient(host, Personas.Cora);
            first = (await cora.GetFromJsonAsync<DashboardSummary>("/api/v1/insights/dashboard", Json, CancellationToken)).ShouldNotBeNull();
            firstTimeline = (await cora.GetFromJsonAsync<PagedResponse<TimelineEntry>>($"/api/v1/insights/cases/{caseId}/timeline?pageSize=100", Json, CancellationToken)).ShouldNotBeNull();
        }

        await using (var restarted = fixture.StartHost(database))
        {
            using var cora = fixture.CreateClient(restarted, Personas.Cora);
            var second = (await cora.GetFromJsonAsync<DashboardSummary>("/api/v1/insights/dashboard", Json, CancellationToken)).ShouldNotBeNull();
            var secondTimeline = (await cora.GetFromJsonAsync<PagedResponse<TimelineEntry>>($"/api/v1/insights/cases/{caseId}/timeline?pageSize=100", Json, CancellationToken)).ShouldNotBeNull();

            second.ActiveCases.ShouldBe(first.ActiveCases);
            second.OpenAlerts.ShouldBe(first.OpenAlerts);
            second.MissedMilestones.ShouldBe(first.MissedMilestones);
            second.ReadmissionRisk.CasesInWindow.ShouldBe(first.ReadmissionRisk.CasesInWindow);
            secondTimeline.Items.ShouldBe(firstTimeline.Items);
            firstTimeline.Items.Count.ShouldBeGreaterThan(0);
        }
    }
}
