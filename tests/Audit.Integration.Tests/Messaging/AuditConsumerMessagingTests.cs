using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audit.Api.Features.RecordEvents;
using Audit.Api.Tests.Infrastructure;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Contracts;
using Monitoring.Contracts;

namespace Audit.Integration.Tests.Messaging;

/// <summary>
/// The audit consumer on the Service Bus emulator: real contract events on their topics, read from the <c>audit</c>
/// subscription through the durable inbox, as the producers' outboxes send them.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class AuditConsumerMessagingTests(AuditIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Event_WithEnvelopeTimeAndTrace_IsAuditedWithThem()
    {
        var caseId = Guid.CreateVersion7();
        var occurredAt = new DateTimeOffset(2026, 12, 3, 14, 15, 16, TimeSpan.Zero).AddTicks(1_234_567);
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        var alert = SyntheticEvents.Create<AlertRaised>(caseId);

        var eventId = await fixture.SendJsonAsync(
            typeof(AlertRaised),
            JsonSerializer.Serialize(alert, CareBridge.BuildingBlocks.Contracts.IntegrationEventJson.Options),
            occurredAt: occurredAt,
            traceParent: $"00-{traceId}-00f067aa0ba902b7-01");

        var record = await fixture.WaitForRecordAsync(eventId);
        record.EventType.ShouldBe("carebridge.monitoring.alert-raised");
        record.Source.ShouldBe("monitoring");
        record.SubjectType.ShouldBe("alert");
        record.SubjectId.ShouldBe(alert.AlertId);
        record.CaseId.ShouldBe(caseId);
        record.TraceId.ShouldBe(traceId);
        record.OccurredAt.ShouldBe(occurredAt.AddTicks(-7), "the CloudEvents time, at the database's precision (microseconds)");
    }

    [IntegrationFact]
    public async Task SameEventId_DeliveredOnTwoTopics_IsAuditedOnce()
    {
        // The inbox de-duplicates by message id per listener; the appender by event id across all of them.
        var caseId = Guid.CreateVersion7();
        var eventId = Guid.CreateVersion7();
        await fixture.SendAsync(SyntheticEvents.Create<TaskCreated>(caseId), eventId);
        await fixture.SendAsync(SyntheticEvents.Create<TaskCompleted>(caseId), eventId);

        var record = await fixture.WaitForRecordAsync(eventId);
        await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken);

        (await fixture.CountRecordsAsync([eventId])).ShouldBe(1);
        record.CaseId.ShouldBe(caseId);
    }

    [IntegrationFact]
    public async Task ManyEventsAtOnce_AcrossTopics_FormOneIntactChain()
    {
        // Every topic's subscription has listeners of its own, so these appends race; the chain's lock serializes them.
        var caseId = Guid.CreateVersion7();
        var sent = await Task.WhenAll(Enumerable.Range(0, 3).SelectMany(_ => AuditedEvents.Types)
            .Select(type => fixture.SendAsync(SyntheticEvents.Create(type, caseId))));

        foreach (var eventId in sent)
        {
            await fixture.WaitForRecordAsync(eventId);
        }

        (await fixture.CountRecordsAsync(sent)).ShouldBe(sent.Length);
        using var ava = fixture.CreateClient(Personas.Ava);
        using var response = await ava.GetAsync("/api/v1/audit-records:verify", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var verified = await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);
        verified.GetProperty("status").GetString().ShouldBe("intact", verified.GetRawText());
        verified.GetProperty("recordCount").GetInt64().ShouldBeGreaterThanOrEqualTo(sent.Length);
    }

    [IntegrationFact]
    public async Task ExportOfACase_AsAva_StreamsItsRecordsAsCsv()
    {
        var caseId = Guid.CreateVersion7();
        var first = await fixture.SendAsync(SyntheticEvents.Create<TaskCreated>(caseId));
        var second = await fixture.SendAsync(SyntheticEvents.Create<TaskCompleted>(caseId));
        await fixture.WaitForRecordAsync(first);
        await fixture.WaitForRecordAsync(second);

        using var ava = fixture.CreateClient(Personas.Ava);
        using var response = await ava.GetAsync($"/api/v1/audit-records:export?caseId={caseId}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("text/csv");
        var lines = (await response.Content.ReadAsStringAsync(CancellationToken)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Length.ShouldBe(3, "a header and the case's two records");
        lines[0].ShouldStartWith("sequence,recordId,eventId,eventType");
    }
}
