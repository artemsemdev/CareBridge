using System.Net;
using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.BatchAcknowledgeAlerts;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Alerts;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// Triage: <c>:acknowledge</c> and <c>:resolve</c> under optimistic concurrency (<c>428</c> without <c>If-Match</c>,
/// <c>412</c> when stale, <c>409</c> for a transition the status does not allow), the batch acknowledge with its
/// per-item outcomes, and the events each change publishes through the outbox.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class AlertTriageTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Acknowledge_Open_RecordsTheUser_ReturnsANewEtag_AndPublishes()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen);

        var (response, session) = await factory.TrackAsync(() => AlertApi.AcknowledgeAsync(client, alert.Id, alert.Etag));

        using (response)
        {
            var acknowledged = await AlertApi.ShouldBeChangedAsync(response);
            acknowledged.Status.ShouldBe(AlertStatus.Acknowledged);
            acknowledged.AcknowledgedBy.ShouldBe(Personas.Cora.Subject);
            acknowledged.AcknowledgedAt.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(alert.RaisedAt);
            acknowledged.Etag.ShouldNotBe(alert.Etag);
            (await AlertApi.GetAsync(client, alert.Id)).ShouldBeEquivalentTo(acknowledged);
            session.SentEvents<Published.AlertAcknowledged>().ShouldHaveSingleItem().ShouldBe(new Published.AlertAcknowledged(
                alert.Id,
                alert.CaseId,
                Published.AlertType.Threshold,
                Published.AlertSeverity.Critical,
                alert.RaisedAt,
                acknowledged.AcknowledgedAt.Value,
                "threshold.oxygen-saturation"));
        }
    }

    [IntegrationFact]
    public async Task Acknowledge_WithoutIfMatch_Returns428_AndChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        using var response = await AlertApi.AcknowledgeAsync(client, alert.Id, ifMatch: null);

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionRequired);
        (await AlertApi.GetAsync(client, alert.Id)).Status.ShouldBe(AlertStatus.Open);
    }

    [IntegrationFact]
    public async Task Acknowledge_StaleEtag_Returns412WithTheCurrentEtag()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        using var response = await AlertApi.AcknowledgeAsync(client, alert.Id, "\"1\"");

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionFailed);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(alert.Etag);
        (await AlertApi.GetAsync(client, alert.Id)).Status.ShouldBe(AlertStatus.Open);
    }

    [IntegrationFact]
    public async Task Acknowledge_Twice_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var acknowledged = await AlertApi.AcknowledgedAsync(client, await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate));

        var (response, session) = await factory.TrackAsync(() => AlertApi.AcknowledgeAsync(client, acknowledged.Id, acknowledged.Etag));

        using (response)
        {
            var problem = await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
            problem.GetProperty("detail").GetString().ShouldBe($"Alert {acknowledged.Id} is Acknowledged; acknowledging it is not allowed in that status.");
            session.SentEvents().ShouldBeEmpty();
        }
    }

    [IntegrationFact]
    public async Task Acknowledge_Missing_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await AlertApi.AcknowledgeAsync(client, Guid.CreateVersion7(), "\"1\"");

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task Resolve_Open_DismissesIt_WithoutAnAcknowledgement_AndPublishesNoNote()
    {
        using var client = factory.CreateClient(Personas.DrLee);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        var (response, session) = await factory.TrackAsync(() => AlertApi.ResolveAsync(client, alert.Id, alert.Etag, "  Rechecked at rest: 84 /min.  "));

        using (response)
        {
            var resolved = await AlertApi.ShouldBeChangedAsync(response);
            resolved.Status.ShouldBe(AlertStatus.Resolved);
            resolved.ResolvedBy.ShouldBe(Personas.DrLee.Subject);
            resolved.ResolutionNote.ShouldBe("Rechecked at rest: 84 /min.");
            resolved.AcknowledgedAt.ShouldBeNull();
            resolved.AcknowledgedBy.ShouldBeNull();
            var published = session.SentEvents<Published.AlertResolved>().ShouldHaveSingleItem();
            published.ShouldBe(new Published.AlertResolved(
                alert.Id,
                alert.CaseId,
                Published.AlertType.Threshold,
                Published.AlertSeverity.High,
                alert.RaisedAt,
                resolved.ResolvedAt!.Value,
                "threshold.heart-rate"));
            JsonSerializer.Serialize(published).ShouldNotContain("Rechecked");
        }
    }

    [IntegrationFact]
    public async Task Resolve_Acknowledged_KeepsTheAcknowledgement()
    {
        using var coordinator = factory.CreateClient(Personas.Cora);
        using var clinician = factory.CreateClient(Personas.DrLee);
        var acknowledged = await AlertApi.AcknowledgedAsync(coordinator, await AlertApi.RaiseAsync(coordinator, AlertApi.CriticalOxygen));

        var resolved = await AlertApi.ResolvedAsync(clinician, acknowledged);

        resolved.AcknowledgedBy.ShouldBe(Personas.Cora.Subject);
        resolved.AcknowledgedAt.ShouldBe(acknowledged.AcknowledgedAt);
        resolved.ResolvedBy.ShouldBe(Personas.DrLee.Subject);
    }

    [IntegrationFact]
    public async Task Resolved_RefusesAcknowledgeAndResolve_With409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var resolved = await AlertApi.ResolvedAsync(client, await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate));

        using var acknowledge = await AlertApi.AcknowledgeAsync(client, resolved.Id, resolved.Etag);
        using var resolve = await AlertApi.ResolveAsync(client, resolved.Id, resolved.Etag);

        await ObservationApi.ShouldBeProblemAsync(acknowledge, HttpStatusCode.Conflict);
        await ObservationApi.ShouldBeProblemAsync(resolve, HttpStatusCode.Conflict);
        (await AlertApi.GetAsync(client, resolved.Id)).ShouldBeEquivalentTo(resolved);
    }

    [IntegrationTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(1001)]
    public async Task Resolve_InvalidNote_Returns400OnTheNote(object? note)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);
        var text = note is int length ? new string('n', length) : (string?)note;

        using var response = await AlertApi.ResolveAsync(client, alert.Id, alert.Etag, text);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["note"]);
        (await AlertApi.GetAsync(client, alert.Id)).Status.ShouldBe(AlertStatus.Open);
    }

    [IntegrationFact]
    public async Task Resolve_WithoutIfMatch_Returns428()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        using var response = await AlertApi.ResolveAsync(client, alert.Id, ifMatch: null);

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionRequired);
    }

    [IntegrationFact]
    public async Task Resolve_StaleEtag_Returns412()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);
        await AlertApi.AcknowledgedAsync(client, alert);

        using var response = await AlertApi.ResolveAsync(client, alert.Id, alert.Etag);

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionFailed);
        (await AlertApi.GetAsync(client, alert.Id)).Status.ShouldBe(AlertStatus.Acknowledged);
    }

    [IntegrationFact]
    public async Task BatchAcknowledge_ReportsEachItem_AndAppliesTheOnesThatMatch()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var fresh = await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen);
        var stale = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);
        var current = await AlertApi.AcknowledgedAsync(client, stale);
        var resolved = await AlertApi.ResolvedAsync(client, await AlertApi.RaiseAsync(client, AlertApi.Fever));
        var missing = Guid.CreateVersion7();
        object[] items =
        [
            new { id = fresh.Id, etag = fresh.Etag },
            new { id = stale.Id, etag = stale.Etag },
            new { id = resolved.Id, etag = resolved.Etag },
            new { id = missing, etag = "\"7\"" },
        ];

        var (response, session) = await factory.TrackAsync(() => AlertApi.BatchAcknowledgeAsync(client, items));

        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
            var results = (await ObservationApi.ReadAsync<BatchAcknowledgeAlertsResponse>(response)).Results;
            results.Select(result => (result.Id, result.Outcome)).ShouldBe(
            [
                (fresh.Id, BatchAcknowledgeOutcome.Acknowledged),
                (stale.Id, BatchAcknowledgeOutcome.PreconditionFailed),
                (resolved.Id, BatchAcknowledgeOutcome.Conflict),
                (missing, BatchAcknowledgeOutcome.NotFound),
            ]);

            var acknowledged = results[0].Alert.ShouldNotBeNull();
            acknowledged.Status.ShouldBe(AlertStatus.Acknowledged);
            acknowledged.AcknowledgedBy.ShouldBe(Personas.Cora.Subject);
            results[0].Etag.ShouldBe(acknowledged.Etag);
            results[0].Detail.ShouldBeNull();
            results[1].Etag.ShouldBe(current.Etag, "a stale item reports the version to read");
            results[1].Alert.ShouldBeNull();
            results[2].Etag.ShouldBe(resolved.Etag);
            results[2].Detail.ShouldNotBeNull().ShouldContain("Resolved");
            results[3].Etag.ShouldBeNull();
            results[3].Detail.ShouldNotBeNull();

            (await AlertApi.GetAsync(client, fresh.Id)).ShouldBeEquivalentTo(acknowledged);
            (await AlertApi.GetAsync(client, stale.Id)).Etag.ShouldBe(current.Etag);
            session.SentEvents<Published.AlertAcknowledged>().ShouldHaveSingleItem().AlertId.ShouldBe(fresh.Id);
        }
    }

    [IntegrationFact]
    public async Task BatchAcknowledge_ResponseUsesTheWireNames()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        using var response = await AlertApi.BatchAcknowledgeAsync(client, [new { id = alert.Id, etag = alert.Etag }]);

        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        var result = body.GetProperty("results")[0];
        result.GetProperty("outcome").GetString().ShouldBe("acknowledged");
        result.GetProperty("etag").GetString().ShouldStartWith("\"");
        result.GetProperty("alert").GetProperty("etag").GetString().ShouldBe(result.GetProperty("etag").GetString());
    }

    public static TheoryData<string, string> InvalidBatches => new()
    {
        { """{ "items": [] }""", "items" },
        { """{ }""", "items" },
        { """{ "items": [ { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01" } ] }""", "items[0].etag" },
        { """{ "items": [ { "etag": "\"1\"" } ] }""", "items[0].id" },
        { """{ "items": [ { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "1" } ] }""", "items[0].etag" },
        { """{ "items": [ { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "W/\"1\"" } ] }""", "items[0].etag" },
        { """{ "items": [ { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "*" } ] }""", "items[0].etag" },
        { """{ "items": [ { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "\"1\"" }, { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "\"2\"" } ] }""", "items[1].id" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidBatches))]
    public async Task BatchAcknowledge_InvalidRequest_Returns400_AndAcknowledgesNothing(string body, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/v1/alerts:batchAcknowledge", content, CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(field);
    }

    [IntegrationFact]
    public async Task BatchAcknowledge_MoreThan100Items_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var items = Enumerable.Range(0, BatchAcknowledgeAlertsRequest.MaxItems + 1)
            .Select(_ => (object)new { id = Guid.CreateVersion7(), etag = "\"1\"" });

        using var response = await AlertApi.BatchAcknowledgeAsync(client, items);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["items"]);
    }
}
