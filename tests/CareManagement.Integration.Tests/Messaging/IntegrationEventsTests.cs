using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Time;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Api.Features.AdvanceMilestones;
using CareManagement.Contracts;
using CareManagement.Integration.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CareManagement.Integration.Tests.Messaging;

/// <summary>
/// The events care-management publishes (#65), delivered through the transactional outbox to the Service Bus emulator
/// and read back from a test tap on each topic: intake, transitions, milestone commands and the scheduler. The intake test
/// also proves the acceptance criterion "events visible in the dashboard trace for an intake": the request's trace runs
/// through the outbox to Wolverine's send spans, and the trace context travels on every message.
/// </summary>
[Collection(CareManagementIntegrationTestGroup.Name)]
public sealed class IntegrationEventsTests(CareManagementIntegrationFixture fixture, ITestOutputHelper output)
{
    private const string SourceName = "CareManagement.Integration.Tests";
    private const string Call = "follow-up-call-48h";

    private static readonly ActivitySource Source = new(SourceName);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Intake_DeliversItsThreeEvents_InTheTraceOfTheRequest()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is SourceName or "Microsoft.AspNetCore" or "Wolverine" or "CareBridge.CareManagement",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        using var client = fixture.CreateClient(Personas.Cora);
        var discharged = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        Guid caseId;
        ActivityTraceId traceId;
        using (var activity = Source.StartActivity("intake").ShouldNotBeNull())
        {
            traceId = activity.TraceId;
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/cases")
            {
                Content = JsonContent.Create(new { patientRef = "PT-700101", primaryDiagnosis = "I50.9", dischargeDate = discharged }),
            };

            // The in-memory test server is reached without an HttpClient handler that propagates the trace, so the test
            // sends the W3C header itself, as a browser's or the BFF's instrumented client does.
            request.Headers.Add("traceparent", activity.Id);
            using var response = await client.SendAsync(request, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
            caseId = (await response.Content.ReadFromJsonAsync<IdOnly>(CancellationToken)).ShouldNotBeNull().Id;
        }

        var (openedMessage, opened) = await fixture.ReadAsync<CaseOpened>(e => e.CaseId == caseId);
        var (changedMessage, changed) = await fixture.ReadAsync<CaseStatusChanged>(e => e.CaseId == caseId);
        var (activatedMessage, activated) = await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId);

        opened.DischargedOn.ShouldBe(discharged);
        (changed.PreviousStatus, changed.Status).ShouldBe((CaseStatus.Open, CaseStatus.Active));
        activated.TemplateCode.ShouldBe("heart-failure");
        activated.Milestones.ShouldNotBeEmpty();

        // On the wire: the versioned alias, the CloudEvents attributes, the contract body without the patient or the
        // diagnosis, and the W3C trace context of the request.
        foreach (var message in new[] { openedMessage, changedMessage, activatedMessage })
        {
            output.WriteLine($"{message.Subject}: {message.Body}");
            message.ApplicationProperties[CloudEventProperties.Source].ShouldBe("/carebridge/care-management");
            message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
            message.Body.ToString().ShouldNotContain("PT-700101");
            message.Body.ToString().ShouldNotContain("I50");
            TraceParentOf(message).ShouldContain(traceId.ToHexString());
        }

        openedMessage.Subject.ShouldBe("carebridge.care-management.case-opened.v1");
        openedMessage.ApplicationProperties[CloudEventProperties.Type].ShouldBe("carebridge.care-management.case-opened");

        // In the dashboard: the request's server span, the intake span under it, and one Wolverine send span per event,
        // all in the trace the request continued.
        string[] types = ["carebridge.care-management.case-opened.v1", "carebridge.care-management.case-status-changed.v1", "carebridge.care-management.care-plan-activated.v1"];
        var trace = await Eventually.ReturnsAsync(
            _ => Task.FromResult(spans.Where(span => span.TraceId == traceId).ToList()),
            list => types.All(type => list.Any(span => IsSend(span, type))),
            TimeSpan.FromSeconds(30),
            "Wolverine's send spans end",
            cancellationToken: CancellationToken);
        foreach (var span in trace.OrderBy(span => span.StartTimeUtc))
        {
            output.WriteLine($"{span.SpanId} <- {span.ParentSpanId} {span.Source.Name} {span.Kind} '{span.DisplayName}' {span.GetTagItem("messaging.message_type")}");
        }

        var server = trace.Single(span => span.Source.Name == "Microsoft.AspNetCore" && span.Kind == ActivityKind.Server);
        trace.ShouldContain(span => span.Source.Name == "CareBridge.CareManagement" && span.DisplayName == "OpenCase" && span.ParentSpanId == server.SpanId);
        foreach (var type in types)
        {
            trace.Single(span => IsSend(span, type)).ParentSpanId.ShouldNotBe(default);
        }
    }

    [IntegrationFact]
    public async Task TransitionsAndMilestoneCommands_DeliverTheirEvents()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = await OpenCaseAsync(client, "PT-700102");
        var (_, activated) = await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId);
        var call = activated.Milestones.Single(m => m.MilestoneCode == Call);
        var reconciliation = activated.Milestones.Single(m => m.MilestoneCode == "medication-reconciliation");

        var planETag = await PlanETagAsync(client, caseId);
        planETag = await PostAsync(client, $"/api/v1/cases/{caseId}/care-plan/milestones/{call.MilestoneId}:complete", planETag, null);
        await PostAsync(client, $"/api/v1/cases/{caseId}/care-plan/milestones/{reconciliation.MilestoneId}:skip", planETag, new { reason = "Synthetic: done before discharge" });
        var caseETag = await CaseETagAsync(client, caseId);
        await PostAsync(client, $"/api/v1/cases/{caseId}:transition", caseETag, new { action = "putOnHold", reason = "Synthetic: travelling" });

        var (_, completed) = await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId);
        (completed.Source, completed.CarePlanId, completed.MilestoneCode).ShouldBe((MilestoneCompletionSource.Manual, activated.CarePlanId, Call));
        var (skippedMessage, skipped) = await fixture.ReadAsync<MilestoneSkipped>(e => e.MilestoneId == reconciliation.MilestoneId);
        skipped.CaseId.ShouldBe(caseId);
        skippedMessage.Body.ToString().ShouldNotContain("Synthetic");
        var (_, onHold) = await fixture.ReadAsync<CaseStatusChanged>(e => e.CaseId == caseId && e.Status == CaseStatus.OnHold);
        onHold.PreviousStatus.ShouldBe(CaseStatus.Active);
    }

    [IntegrationFact]
    public async Task TheScheduler_DeliversMilestoneMissed_ExactlyOnce()
    {
        // The producer's half of #71's acceptance test ("a missed milestone in a test with a fake clock raises exactly one
        // alert"): the scheduler runs at instants of a fake clock, and the milestone is published missed once, however
        // often it runs afterwards. Monitoring.Integration.Tests' MilestoneMissedConsumerTests consumes this message.
        using var client = fixture.CreateClient(Personas.Cora);
        var caseId = await OpenCaseAsync(client, "PT-700103");
        var (_, activated) = await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId);
        var call = activated.Milestones.Single(m => m.MilestoneCode == Call);
        var clock = TestClock.Create(new DateTimeOffset(call.DueOn.AddDays(10).ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero));
        var missedAt = clock.GetUtcNow();

        await RunSchedulerAsync(clock.GetUtcNow());
        clock.Advance(TimeSpan.FromDays(1));
        await RunSchedulerAsync(clock.GetUtcNow());

        var (message, missed) = await fixture.ReadAsync<MilestoneMissed>(e => e.MilestoneId == call.MilestoneId);
        missed.ShouldBe(new MilestoneMissed(call.MilestoneId, activated.CarePlanId, caseId, Call, call.DueOn, missedAt));
        message.Subject.ShouldBe("carebridge.care-management.milestone-missed.v1");
        (await fixture.ReadAllAsync<MilestoneMissed>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(3)))
            .Count.ShouldBe(1, "the scheduler never moves a missed milestone: a later run publishes nothing for it");
    }

    private static async Task<Guid> OpenCaseAsync(HttpClient client, string patientRef)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/cases",
            new { patientRef, primaryDiagnosis = "I50.9", dischargeDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<IdOnly>(CancellationToken)).ShouldNotBeNull().Id;
    }

    private static async Task<EntityTagHeaderValue> PlanETagAsync(HttpClient client, Guid caseId)
    {
        using var response = await client.GetAsync($"/api/v1/cases/{caseId}/care-plan", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return response.Headers.ETag.ShouldNotBeNull();
    }

    private static async Task<EntityTagHeaderValue> CaseETagAsync(HttpClient client, Guid caseId)
    {
        using var response = await client.GetAsync($"/api/v1/cases/{caseId}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return response.Headers.ETag.ShouldNotBeNull();
    }

    private static async Task<EntityTagHeaderValue> PostAsync(HttpClient client, string path, EntityTagHeaderValue ifMatch, object? body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.IfMatch.Add(ifMatch);
        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return response.Headers.ETag.ShouldNotBeNull();
    }

    private static bool IsSend(Activity span, string messageType) =>
        span.Source.Name == "Wolverine" && span.Kind == ActivityKind.Producer && (span.GetTagItem("messaging.message_type") as string) == messageType;

    private static string TraceParentOf(ServiceBusReceivedMessage message) =>
        message.ApplicationProperties.TryGetValue("parent-id", out var value) ? value?.ToString() ?? string.Empty : string.Empty;

    private async Task RunSchedulerAsync(DateTimeOffset now)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MilestoneScheduler>().RunOnceAsync(now, CancellationToken);
    }

    private sealed record IdOnly(Guid Id);
}
