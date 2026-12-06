using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Tests.Infrastructure;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Microsoft.AspNetCore.Mvc;
using Mo = Monitoring.Contracts;

namespace Insights.Api.Tests.Features;

/// <summary>
/// The query API against the in-memory oracle: the SQL behind each endpoint gives what the Domain's read models compute
/// from every archived event, and the timeline pages, filters and validates as the API conventions say.
/// </summary>
[Collection(InsightsApiTestGroup.Name)]
public sealed class QueryTests(InsightsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Dashboard_MatchesTheOracle_AndCountsTheNewCase()
    {
        using var omar = factory.CreateClient(Personas.Omar);
        var before = await InsightsApi.GetAsync<DashboardSummary>(omar, "/api/v1/insights/dashboard");
        await InsightsApi.InvokeAllAsync(factory, InsightsApi.CaseHistory(DateTimeOffset.UtcNow).Events);

        var after = await InsightsApi.GetAsync<DashboardSummary>(omar, "/api/v1/insights/dashboard");

        after.ShouldBe(InsightsReadModels.Dashboard(await InsightsApi.OracleAsync(factory), after.AsOf));
        after.ActiveCases.ShouldBe(before.ActiveCases + 1);
        after.OpenAlerts.Critical.ShouldBe(before.OpenAlerts.Critical + 1);
        after.OpenAlerts.Escalated.ShouldBe(before.OpenAlerts.Escalated + 1);
        after.Tasks.Overdue.ShouldBe(before.Tasks.Overdue + 1);
        after.MissedMilestones.ShouldBe(before.MissedMilestones + 1);
        after.UpcomingAppointments.ShouldBe(before.UpcomingAppointments + 1);
        after.ReadmissionRisk.AtRiskCases.ShouldBe(before.ReadmissionRisk.AtRiskCases + 1);
    }

    [IntegrationFact]
    public async Task Workload_MatchesTheOracle()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        await InsightsApi.InvokeAllAsync(factory, InsightsApi.CaseHistory(DateTimeOffset.UtcNow).Events);

        var workload = await InsightsApi.GetAsync<WorkloadBody>(cora, "/api/v1/insights/workload");

        workload.Items.ShouldBe(InsightsReadModels.Workload(await InsightsApi.OracleAsync(factory), workload.AsOf));
        workload.Items.ShouldContain(row => row.AssigneeUserId == Guid.Parse("6a1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d") && row.OverdueTasks >= 1);
    }

    [IntegrationFact]
    public async Task AlertStats_AndTaskSla_MatchTheOracle_OverARange()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);
        var now = DateTimeOffset.UtcNow;
        await InsightsApi.InvokeAllAsync(factory, InsightsApi.CaseHistory(now).Events);
        var to = DateOnly.FromDateTime(now.UtcDateTime);
        var from = to.AddDays(-6);

        var alerts = await InsightsApi.GetAsync<AlertStatsBody>(drLee, $"/api/v1/insights/alert-stats?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var sla = await InsightsApi.GetAsync<TaskSlaBody>(drLee, $"/api/v1/insights/task-sla?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

        var oracle = await InsightsApi.OracleAsync(factory);
        alerts.From.ShouldBe(from);
        alerts.Days.ShouldBe(InsightsReadModels.AlertStats(oracle, from, to));
        alerts.Days.Sum(day => day.Raised).ShouldBeGreaterThanOrEqualTo(2);
        sla.Days.ShouldBe(InsightsReadModels.TaskSla(oracle, from, to));
        sla.CompletedOnTime.ShouldBe(sla.Days.Sum(day => day.CompletedOnTime));
        sla.ComplianceRate.ShouldBe(sla.CompletedOnTime + sla.CompletedLate == 0 ? null : (double)sla.CompletedOnTime / (sla.CompletedOnTime + sla.CompletedLate));
    }

    [IntegrationFact]
    public async Task AlertStats_CountAnAlertRaisedFromABackDatedReading_OnTheReadingsDay()
    {
        // The demo generator's history (#306): a reading from 12 days ago arrives now and monitoring raises its alert now.
        using var omar = factory.CreateClient(Personas.Omar);
        var now = DateTimeOffset.UtcNow;
        var takenAt = now.AddDays(-12);
        var readingDay = AlertDayStats.DayOf(takenAt);
        var today = AlertDayStats.DayOf(now);
        var before = await InsightsApi.GetAsync<AlertStatsBody>(omar, "/api/v1/insights/alert-stats");

        await InsightsApi.InvokeAsync(factory, new Mo.AlertRaised(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Mo.AlertType.Threshold,
            Mo.AlertSeverity.Low,
            now,
            "threshold.heart-rate",
            1,
            Guid.CreateVersion7(),
            EffectiveAt: takenAt));

        var after = await InsightsApi.GetAsync<AlertStatsBody>(omar, "/api/v1/insights/alert-stats");
        Raised(after, readingDay).ShouldBe(Raised(before, readingDay) + 1, "the alert counts on the day of its reading");
        Raised(after, today).ShouldBe(Raised(before, today), "not on the day monitoring raised it");
        after.Days.ShouldBe(InsightsReadModels.AlertStats(await InsightsApi.OracleAsync(factory), after.From, after.To));

        static int Raised(AlertStatsBody body, DateOnly day) =>
            body.Days.Single(row => row.Day == day && row.Severity == Domain.Events.AlertSeverity.Low).Raised;
    }

    [IntegrationFact]
    public async Task Charts_DefaultToTheLast30Days()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        var alerts = await InsightsApi.GetAsync<AlertStatsBody>(cora, "/api/v1/insights/alert-stats");
        var sla = await InsightsApi.GetAsync<TaskSlaBody>(cora, "/api/v1/insights/task-sla");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        alerts.To.ShouldBeInRange(today.AddDays(-1), today);
        alerts.From.ShouldBe(alerts.To.AddDays(-29));
        alerts.Days.Count.ShouldBe(30 * 4);
        sla.Days.Count.ShouldBe(30);
    }

    [IntegrationFact]
    public async Task Timeline_PagesNewestFirst_FiltersByCategory_AndKeepsItsCursorToTheCase()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var (caseId, events) = InsightsApi.CaseHistory(DateTimeOffset.UtcNow);
        await InsightsApi.InvokeAllAsync(factory, events);

        var pages = new List<TimelineEntry>();
        string? cursor = null;
        do
        {
            var page = await InsightsApi.GetAsync<PagedResponse<TimelineEntry>>(
                cora, $"/api/v1/insights/cases/{caseId}/timeline?pageSize=7{(cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor))}");
            pages.AddRange(page.Items);
            cursor = page.NextCursor;
            page.HasMore.ShouldBe(cursor is not null);
        }
        while (cursor is not null);

        var oracle = (await InsightsApi.OracleAsync(factory)).Timeline.Values.Where(entry => entry.CaseId == caseId)
            .OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.EventId).ToList();
        pages.ShouldBe(oracle);

        var alertsAndTasks = await InsightsApi.GetAsync<PagedResponse<TimelineEntry>>(cora, $"/api/v1/insights/cases/{caseId}/timeline?category=alert&category=task&pageSize=100");
        alertsAndTasks.Items.Select(entry => entry.Category).Distinct().Order().ShouldBe([TimelineCategory.Alert, TimelineCategory.Task]);
        alertsAndTasks.Items.Count.ShouldBe(oracle.Count(entry => entry.Category is TimelineCategory.Alert or TimelineCategory.Task));
        alertsAndTasks.Items.Where(entry => entry.Category == TimelineCategory.Alert).ShouldAllBe(entry => entry.Severity != null && entry.AlertId != null);

        var first = await InsightsApi.GetAsync<PagedResponse<TimelineEntry>>(cora, $"/api/v1/insights/cases/{caseId}/timeline?pageSize=1");
        using var otherCase = await cora.GetAsync($"/api/v1/insights/cases/{Guid.CreateVersion7()}/timeline?cursor={Uri.EscapeDataString(first.NextCursor!)}", CancellationToken);
        otherCase.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a cursor belongs to its case");
    }

    [IntegrationFact]
    public async Task Timeline_OfACaseWithoutEvents_IsEmpty()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        var page = await InsightsApi.GetAsync<PagedResponse<TimelineEntry>>(cora, $"/api/v1/insights/cases/{Guid.CreateVersion7()}/timeline");

        page.Items.ShouldBeEmpty();
        page.HasMore.ShouldBeFalse();
    }

    [IntegrationTheory]
    [InlineData("/api/v1/insights/cases/0190d000-0000-7000-8000-000000900001/timeline?category=vitals", "category")]
    [InlineData("/api/v1/insights/cases/0190d000-0000-7000-8000-000000900001/timeline?category=Alert", "category")]
    [InlineData("/api/v1/insights/cases/00000000-0000-0000-0000-000000000000/timeline", "caseId")]
    [InlineData("/api/v1/insights/cases/0190d000-0000-7000-8000-000000900001/timeline?pageSize=0", "pageSize")]
    [InlineData("/api/v1/insights/cases/0190d000-0000-7000-8000-000000900001/timeline?cursor=not-a-cursor", "cursor")]
    [InlineData("/api/v1/insights/alert-stats?from=2026-12-04&to=2026-12-01", "from")]
    [InlineData("/api/v1/insights/alert-stats?from=2025-01-01&to=2026-12-01", "to")]
    [InlineData("/api/v1/insights/task-sla?from=2026-12-04&to=2026-12-01", "from")]
    [InlineData("/api/v1/insights/task-sla?from=2025-01-01&to=2026-12-01", "to")]
    public async Task InvalidParameters_AreValidationProblems_OnTheParameter(string path, string parameter)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync(path, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(CancellationToken)).ShouldNotBeNull();
        problem.Errors.Keys.ShouldContain(parameter);
    }

    private sealed record WorkloadBody(DateTimeOffset AsOf, IReadOnlyList<CoordinatorWorkload> Items);

    private sealed record AlertStatsBody(DateOnly From, DateOnly To, IReadOnlyList<AlertDayStats> Days);

    private sealed record TaskSlaBody(DateOnly From, DateOnly To, int CompletedOnTime, int CompletedLate, double? ComplianceRate, IReadOnlyList<TaskSlaDay> Days);
}
