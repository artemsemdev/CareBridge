using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.SummarizeAlerts;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// Reading alerts: <c>GET /api/v1/alerts</c> (filters, triage order, cursor), <c>GET /api/v1/alerts/{id}</c> (ETag) and
/// <c>GET /api/v1/alerts:summarize</c>. The database is shared, so every test reads the alerts of its own case.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class AlertQueryTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_IsInTriageOrder_AndTheCursorWalksIt()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.Fever(caseId), 1);
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.FastHeartRate(caseId), 2);
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.CriticalOxygen(caseId), 3);
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.HighDiastolic(caseId), 4);

        var first = await AlertApi.ListAsync(client, $"caseId={caseId}&pageSize=2");
        var second = await AlertApi.ListAsync(client, $"caseId={caseId}&pageSize=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");

        first.HasMore.ShouldBeTrue();
        second.HasMore.ShouldBeFalse();
        second.NextCursor.ShouldBeNull();
        first.Items.Concat(second.Items).Select(alert => (alert.Severity, alert.RuleId)).ShouldBe(
        [
            (Severity.Critical, "threshold.oxygen-saturation"),
            (Severity.High, "threshold.heart-rate"),
            (Severity.High, "threshold.diastolic-blood-pressure"),
            (Severity.Medium, "threshold.body-temperature"),
        ]);
    }

    [IntegrationFact]
    public async Task List_FiltersCombineWithAnd_AndRepeatedValuesWithOr()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.Fever(caseId), 1);
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.FastHeartRate(caseId), 2);
        var alerts = await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.CriticalOxygen(caseId), 3);
        var heartRate = alerts.Single(alert => alert.RuleId == "threshold.heart-rate");
        await AlertApi.AcknowledgedAsync(client, heartRate);

        async Task<IEnumerable<string?>> RulesAsync(string filter) =>
            (await AlertApi.ListAsync(client, $"caseId={caseId}&{filter}")).Items.Select(alert => alert.RuleId);

        (await RulesAsync("status=open")).ShouldBe(["threshold.oxygen-saturation", "threshold.body-temperature"]);
        (await RulesAsync("status=acknowledged")).ShouldBe(["threshold.heart-rate"]);
        (await RulesAsync("status=open&status=acknowledged")).Count().ShouldBe(3);
        (await RulesAsync("status=resolved")).ShouldBeEmpty();
        (await RulesAsync("severity=critical&severity=medium")).ShouldBe(["threshold.oxygen-saturation", "threshold.body-temperature"]);
        (await RulesAsync("severity=high&status=open")).ShouldBeEmpty();
        (await RulesAsync("type=threshold")).Count().ShouldBe(3);
        (await RulesAsync("type=trend&type=missedMilestone")).ShouldBeEmpty();
        (await RulesAsync("escalated=false")).Count().ShouldBe(3);
        (await RulesAsync("escalated=true")).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task List_EveryItemCarriesItsEtag()
    {
        using var client = factory.CreateClient(Personas.DrLee);
        var raised = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        var fetched = await AlertApi.GetAsync(client, raised.Id);

        fetched.Etag.ShouldBe(raised.Etag);
        fetched.ShouldBeEquivalentTo(raised);
    }

    [IntegrationFact]
    public async Task EscalationDueAt_IsRaisedAtPlusTheSla_ForAnOpenCriticalAlertOnly()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.FastHeartRate(caseId), 1);
        var alerts = await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.CriticalOxygen(caseId), 2);
        var critical = alerts.Single(alert => alert.Severity == Severity.Critical);
        var high = alerts.Single(alert => alert.Severity == Severity.High);

        // The default SLA (Monitoring:Alerts:CriticalAcknowledgementSla): 15 minutes.
        critical.EscalationDueAt.ShouldBe(critical.RaisedAt + TimeSpan.FromMinutes(15));
        (await AlertApi.GetAsync(client, critical.Id)).EscalationDueAt.ShouldBe(critical.EscalationDueAt);
        high.EscalationDueAt.ShouldBeNull();

        // Acknowledged in time: nothing is due any more.
        (await AlertApi.AcknowledgedAsync(client, critical)).EscalationDueAt.ShouldBeNull();
    }

    [IntegrationTheory]
    [InlineData("status=closed", "status")]
    [InlineData("status=Open", "status")]
    [InlineData("severity=urgent", "severity")]
    [InlineData("severity=3", "severity")]
    [InlineData("type=missed-milestone", "type")]
    [InlineData("caseId=00000000-0000-0000-0000-000000000000", "caseId")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    public async Task List_InvalidParameter_Returns400OnIt(string query, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/alerts?{query}", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe([field]);
    }

    [IntegrationFact]
    public async Task Get_Missing_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/alerts/{Guid.CreateVersion7()}", CancellationToken);

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task Get_RuleAlert_CarriesTheEvidenceWithoutTrailingZeros()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var observation = await ObservationApi.RecordAsync(client, AlertApi.CriticalOxygen(caseId));
        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 1, "86 % raises a critical alert")).Single();

        var fetched = await AlertApi.GetAsync(client, alert.Id);

        fetched.CaseId.ShouldBe(caseId);
        fetched.Type.ShouldBe(AlertType.Threshold);
        fetched.Status.ShouldBe(AlertStatus.Open);
        fetched.Title.ShouldBe("Critical oxygen saturation");
        fetched.RuleVersion.ShouldBe(1);
        fetched.ObservationCode.ShouldBe("59408-5");
        fetched.ObservationId.ShouldBe(observation.Id);
        fetched.ObservationIds.ShouldBe([observation.Id]);
        fetched.MilestoneId.ShouldBeNull();
        fetched.RepeatCount.ShouldBe(0);
        fetched.LastOccurredAt.ShouldBe(fetched.RaisedAt);
        var evidence = fetched.Evidence.ShouldNotBeNull();
        evidence.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe("90");
        evidence.Readings.ShouldHaveSingleItem().Value.ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe("86");
        evidence.Readings[0].Unit.ShouldBe("%");
        evidence.Readings[0].EffectiveAt.ShouldBe(observation.EffectiveAt);
    }

    [IntegrationFact]
    public async Task Summarize_CountsOpenAndAcknowledgedBySeverity()
    {
        using var client = factory.CreateClient(Personas.Omar);
        using var coordinator = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await AlertApi.RecordAndWaitAsync(coordinator, caseId, AlertApi.Fever(caseId), 1);
        await AlertApi.RecordAndWaitAsync(coordinator, caseId, AlertApi.FastHeartRate(caseId), 2);
        await AlertApi.RecordAndWaitAsync(coordinator, caseId, AlertApi.HighDiastolic(caseId), 3);
        var alerts = await AlertApi.RecordAndWaitAsync(coordinator, caseId, AlertApi.CriticalOxygen(caseId), 4);
        var fever = alerts.Single(alert => alert.Severity == Severity.Medium);
        var heartRate = alerts.Single(alert => alert.RuleId == "threshold.heart-rate");
        await AlertApi.AcknowledgedAsync(coordinator, heartRate);
        await AlertApi.ResolvedAsync(coordinator, fever);

        using var response = await client.GetAsync($"/api/v1/alerts:summarize?caseId={caseId}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var summary = await ObservationApi.ReadAsync<AlertSummaryResponse>(response);
        summary.ShouldBe(new AlertSummaryResponse(new AlertCounts(0, 0, 1, 1), new AlertCounts(0, 0, 1, 0), Escalated: 0));
        summary.Open.Total.ShouldBe(2);
    }

    [IntegrationFact]
    public async Task Summarize_WithoutACase_CountsEveryCase()
    {
        using var client = factory.CreateClient(Personas.Cora);
        await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen);

        using var response = await client.GetAsync("/api/v1/alerts:summarize", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ObservationApi.ReadAsync<AlertSummaryResponse>(response)).Open.Critical.ShouldBeGreaterThanOrEqualTo(1);
    }

    [IntegrationFact]
    public async Task Summarize_EmptyCaseId_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/alerts:summarize?caseId={Guid.Empty}", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["caseId"]);
    }
}
