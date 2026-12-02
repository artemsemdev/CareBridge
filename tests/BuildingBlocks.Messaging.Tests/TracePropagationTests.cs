using System.Collections.Concurrent;
using System.Diagnostics;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// The W3C trace context flows from the HTTP request through the outbox and the broker into the handler, so the Aspire
/// dashboard shows one trace from the request to the consumer (#42, ADR-016 §5).
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class TracePropagationTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private const string SourceName = "BuildingBlocks.Messaging.Tests";

    private static readonly ActivitySource Source = new(SourceName);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Handler_RunsInTheTraceOfTheRequestThatPublished()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        Guid intakeId;
        ActivityTraceId traceId;
        using (var activity = Source.StartActivity("register intake").ShouldNotBeNull())
        {
            traceId = activity.TraceId;
            intakeId = (await fixture.RegisterAsync(Reference.New("trace"))).Id;
        }

        var handled = await Eventually.ReturnsAsync(ct => fixture.HandledAsync(intakeId, ct), h => h.Count > 0, TimeSpan.FromSeconds(30), "the event is handled", cancellationToken: CancellationToken);

        handled[0].TraceId.ShouldBe(traceId.ToHexString());
        output.WriteLine($"Test trace {traceId}: the consumer's handler ran in the same trace.");

        // On the wire: Wolverine carries the W3C trace context of the producer's span in an application property.
        var message = await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intakeId, TimeSpan.FromSeconds(30));
        var carrier = message.ApplicationProperties.SingleOrDefault(property => property.Value?.ToString()?.Contains(traceId.ToHexString(), StringComparison.Ordinal) == true);
        output.WriteLine($"Trace context on the wire: {carrier.Key}={carrier.Value}");
        carrier.Key.ShouldNotBeNull();
        carrier.Value.ShouldNotBeNull().ToString().ShouldNotBeNull().ShouldMatch("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$");
    }

    /// <summary>
    /// The span tree of a publish through the outbox, as the dashboard shows it. Wolverine's producer span (<c>send</c>)
    /// and the consumer's handler span are both children of the span that published the event, the HTTP request's server
    /// span: Wolverine writes that span's <c>traceparent</c> into the envelope (<c>parent-id</c>) when the event enters
    /// the outbox, before the producer span exists.
    /// </summary>
    [IntegrationFact]
    public async Task SpanTree_RunsFromTheHttpRequestThroughTheOutboxToTheHandler()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is SourceName or "System.Net.Http" or "Microsoft.AspNetCore" or "Wolverine",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        ActivityTraceId traceId;
        using (var activity = Source.StartActivity("register intake").ShouldNotBeNull())
        {
            traceId = activity.TraceId;
            await fixture.RegisterAsync(Reference.New("span-tree"));
        }

        var handler = await Eventually.ReturnsAsync(
            _ => Task.FromResult(spans.FirstOrDefault(span =>
                span.TraceId == traceId
                && span.Source.Name == "Wolverine"
                && (span.GetTagItem("message.handler") as string)?.EndsWith(".IntakeRegisteredHandler", StringComparison.Ordinal) == true)),
            span => span is not null,
            TimeSpan.FromSeconds(30),
            "the handler span ends",
            cancellationToken: CancellationToken);

        var trace = spans.Where(span => span.TraceId == traceId).ToList();
        foreach (var span in trace.OrderBy(span => span.StartTimeUtc))
        {
            output.WriteLine($"{span.SpanId} <- {span.ParentSpanId} {span.Source.Name} {span.Kind} '{span.DisplayName}'");
        }

        var request = trace.Single(span => span.Source.Name == "Microsoft.AspNetCore" && span.Kind == ActivityKind.Server);
        request.DisplayName.ShouldBe("POST /intakes");

        var send = trace.Single(span => span.Source.Name == "Wolverine" && span.Kind == ActivityKind.Producer);
        send.ParentSpanId.ShouldBe(request.SpanId);
        send.GetTagItem("messaging.message_type").ShouldBe("carebridge.sample-producer.intake-registered.v1");

        handler.ShouldNotBeNull().ParentSpanId.ShouldBe(request.SpanId);
        handler.GetTagItem("messaging.message_type").ShouldBe("carebridge.sample-producer.intake-registered.v1");
    }
}
