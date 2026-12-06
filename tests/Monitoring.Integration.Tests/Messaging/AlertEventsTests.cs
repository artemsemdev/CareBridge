using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Contracts;
using Monitoring.Integration.Tests.Infrastructure;

namespace Monitoring.Integration.Tests.Messaging;

/// <summary>
/// The alert lifecycle end to end, on PostgreSQL and the Service Bus emulator: an abnormal reading raises an alert within
/// a bounded wait and <c>alert-raised</c> reaches the broker through the outbox, with the reading's effective time next to
/// the raise time, also for a back-dated reading; a Critical alert nobody acknowledges is
/// escalated by its scheduled message on the durable local queue (the SLA is a few seconds here); acknowledging and
/// resolving publish their events. No event carries the reading, the title or the note. Every reading is synthetic.
/// </summary>
[Collection(MonitoringIntegrationTestGroup.Name)]
public sealed class AlertEventsTests(MonitoringIntegrationFixture fixture, ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AbnormalReading_RaisesAnAlertWithin30Seconds_AndPublishesAlertRaised_WithoutTheReading()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var observationId = await RecordAsync(client, caseId, code: "8867-4", value: 134m, unit: "/min");

        var alert = await WaitForAlertAsync(client, caseId, element => true, "134 /min raises an alert");
        var alertId = alert.GetProperty("id").GetGuid();
        alert.GetProperty("severity").GetString().ShouldBe("high");
        alert.GetProperty("observationId").GetGuid().ShouldBe(observationId);

        var message = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertRaisedTopic, alertId, Timeout);
        message.Subject.ShouldBe("carebridge.monitoring.alert-raised.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        var json = message.Body.ToString();
        var raised = JsonSerializer.Deserialize<AlertRaised>(json, IntegrationEventJson.Options).ShouldNotBeNull();
        raised.ShouldBe(new AlertRaised(
            alertId,
            caseId,
            AlertType.Threshold,
            AlertSeverity.High,
            alert.GetProperty("raisedAt").GetDateTimeOffset(),
            "threshold.heart-rate",
            1,
            observationId,
            EffectiveAt: ReadingTime(alert)));
        JsonElement.Parse(json).EnumerateObject().Select(property => property.Name).ShouldBe(
            ["alertId", "caseId", "alertType", "severity", "raisedAt", "ruleCode", "ruleVersion", "observationId", "milestoneId", "effectiveAt"],
            "ids, codes and instants only: never the reading, its unit or the title");
        json.ShouldNotContain("/min");
        json.ShouldNotContain("High heart rate");
        output.WriteLine($"Alert {alertId}: {message.Subject} delivered as message {message.MessageId}.");
    }

    [IntegrationFact]
    public async Task BackDatedReading_PublishesAlertRaised_WithTheReadingsTime_AndTheRaiseTime()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var takenAt = DateTimeOffset.UtcNow.AddDays(-9);
        var before = DateTimeOffset.UtcNow;
        await RecordAsync(client, caseId, code: "8867-4", value: 134m, unit: "/min", effectiveAt: takenAt);

        var alert = await WaitForAlertAsync(client, caseId, element => true, "a back-dated 134 /min raises an alert");

        var message = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertRaisedTopic, alert.GetProperty("id").GetGuid(), Timeout);
        var raised = JsonSerializer.Deserialize<AlertRaised>(message.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        raised.EffectiveAt.ShouldBe(ReadingTime(alert));
        raised.EffectiveAt!.Value.ShouldBe(takenAt, TimeSpan.FromMilliseconds(1), "the reading's own time: insights counts the alert on its day");
        raised.RaisedAt.ShouldBe(alert.GetProperty("raisedAt").GetDateTimeOffset());
        raised.RaisedAt.ShouldBeGreaterThanOrEqualTo(before.AddSeconds(-1), "monitoring raises it when the reading arrives");
    }

    [IntegrationFact]
    public async Task UnacknowledgedCriticalAlert_IsEscalatedByItsScheduledMessage_AndPublishesAlertEscalated()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId, code: "59408-5", value: 85m, unit: "%");

        var alert = await WaitForAlertAsync(
            client,
            caseId,
            element => element.GetProperty("escalatedAt").ValueKind != JsonValueKind.Null,
            $"the critical alert is escalated once the {MonitoringIntegrationFixture.CriticalAcknowledgementSla} SLA has passed");

        var alertId = alert.GetProperty("id").GetGuid();
        var raisedAt = alert.GetProperty("raisedAt").GetDateTimeOffset();
        var escalatedAt = alert.GetProperty("escalatedAt").GetDateTimeOffset();
        escalatedAt.ShouldBeGreaterThanOrEqualTo(raisedAt + MonitoringIntegrationFixture.CriticalAcknowledgementSla);
        alert.GetProperty("status").GetString().ShouldBe("open");

        var message = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertEscalatedTopic, alertId, Timeout);
        message.Subject.ShouldBe("carebridge.monitoring.alert-escalated.v1");
        JsonSerializer.Deserialize<AlertEscalated>(message.Body.ToString(), IntegrationEventJson.Options).ShouldBe(new AlertEscalated(
            alertId, caseId, AlertType.Threshold, AlertSeverity.Critical, raisedAt, escalatedAt, "threshold.oxygen-saturation"));
    }

    [IntegrationFact]
    public async Task AcknowledgeAndResolve_PublishTheirEvents_WithoutTheNote()
    {
        using var client = fixture.CreateClient(Personas.DrLee);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId, code: "8310-5", value: 39.2m, unit: "Cel");
        var alert = await WaitForAlertAsync(client, caseId, element => true, "39.2 Cel raises an alert");
        var alertId = alert.GetProperty("id").GetGuid();

        var acknowledged = await SendAsync(client, $"/api/v1/alerts/{alertId}:acknowledge", alert.GetProperty("etag").GetString()!, body: null);
        var resolved = await SendAsync(client, $"/api/v1/alerts/{alertId}:resolve", acknowledged.GetProperty("etag").GetString()!, new { note = "Antipyretic given; rechecked at 37.4." });

        var acknowledgedEvent = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertAcknowledgedTopic, alertId, Timeout);
        JsonSerializer.Deserialize<AlertAcknowledged>(acknowledgedEvent.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull()
            .AcknowledgedAt.ShouldBe(acknowledged.GetProperty("acknowledgedAt").GetDateTimeOffset());
        var resolvedEvent = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertResolvedTopic, alertId, Timeout);
        var json = resolvedEvent.Body.ToString();
        var body = JsonSerializer.Deserialize<AlertResolved>(json, IntegrationEventJson.Options).ShouldNotBeNull();
        body.ResolvedAt.ShouldBe(resolved.GetProperty("resolvedAt").GetDateTimeOffset());
        body.AcknowledgedAt.ShouldBe(acknowledged.GetProperty("acknowledgedAt").GetDateTimeOffset());
        json.ShouldNotContain("Antipyretic");
        json.ShouldNotContain(Personas.DrLee.Subject);
    }

    private static async Task<Guid> RecordAsync(
        HttpClient client, Guid caseId, string code, decimal value, string unit, DateTimeOffset? effectiveAt = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observations")
        {
            Content = JsonContent.Create(new
            {
                caseId,
                code,
                value,
                unit,
                effectiveAt = effectiveAt ?? DateTimeOffset.UtcNow.AddMinutes(-5),
                source = "device",
            }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken)).GetProperty("id").GetGuid();
    }

    // The effective time of the reading that raised the alert, as monitoring stored it: its evidence's only reading.
    private static DateTimeOffset ReadingTime(JsonElement alert) =>
        alert.GetProperty("evidence").GetProperty("readings")[0].GetProperty("effectiveAt").GetDateTimeOffset();

    private static Task<JsonElement> WaitForAlertAsync(HttpClient client, Guid caseId, Func<JsonElement, bool> until, string because) =>
        Eventually.ReturnsAsync(
            async _ =>
            {
                var page = JsonElement.Parse(await client.GetStringAsync($"/api/v1/alerts?caseId={caseId}", CancellationToken));
                return page.GetProperty("items").EnumerateArray().FirstOrDefault();
            },
            alert => alert.ValueKind == JsonValueKind.Object && until(alert),
            Timeout,
            because,
            cancellationToken: CancellationToken);

    private static async Task<JsonElement> SendAsync(HttpClient client, string path, string etag, object? body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, CancellationToken);
        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, raw);
        return JsonElement.Parse(raw);
    }
}
