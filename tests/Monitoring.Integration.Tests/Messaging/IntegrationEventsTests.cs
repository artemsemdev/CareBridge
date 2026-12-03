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
/// <c>observation-recorded</c> end to end: recording a reading commits the row and the event together, and the outbox
/// relays the event to Service Bus under its versioned name, without the reading's value or unit.
/// </summary>
[Collection(MonitoringIntegrationTestGroup.Name)]
public sealed class IntegrationEventsTests(MonitoringIntegrationFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task RecordObservation_PublishesObservationRecorded_WithoutTheReading_AndDrainsTheOutbox()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var effectiveAt = DateTimeOffset.UtcNow.AddMinutes(-15);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observations")
        {
            Content = JsonContent.Create(new { caseId, code = "2339-0", value = 187.5m, unit = "mg/dL", effectiveAt, source = "manual" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var id = JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken)).GetProperty("id").GetGuid();

        var message = await fixture.ReadTapAsync(MonitoringIntegrationFixture.ObservationRecordedTopic, id, Timeout);

        // Wolverine's Service Bus mapper carries the message type, carebridge.<context>.<event>.v<version>, in Subject.
        message.Subject.ShouldBe("carebridge.monitoring.observation-recorded.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        var json = message.Body.ToString();
        var body = JsonSerializer.Deserialize<ObservationRecorded>(json, IntegrationEventJson.Options).ShouldNotBeNull();
        body.ObservationId.ShouldBe(id);
        body.CaseId.ShouldBe(caseId);
        body.ObservationCode.ShouldBe("2339-0");
        body.EffectiveAt.ShouldBe(effectiveAt, TimeSpan.FromMilliseconds(1)); // PostgreSQL stores microseconds
        json.ShouldNotContain("187.5");
        json.ShouldNotContain("mg/dL");
        await Eventually.UntilAsync(
            async _ => await MonitoringIntegrationFixture.ScalarAsync(fixture.Database, Outbox) == 0,
            Timeout,
            "the outbox drains",
            cancellationToken: CancellationToken);
        output.WriteLine($"Observation {id}: {message.Subject} delivered as message {message.MessageId}; outbox drained.");
    }
}
