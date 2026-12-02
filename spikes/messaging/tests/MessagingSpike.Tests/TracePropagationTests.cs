using System.Diagnostics;

namespace MessagingSpike.Tests;

/// <summary>Behavior 5: W3C trace context crosses the broker, so the consumer span joins the producer's trace.</summary>
public sealed class TracePropagationTests(MessagingFixture fx, ITestOutputHelper output)
{
    private static readonly ActivitySource Source = new("MessagingSpike.Tests");

    [Fact]
    public async Task ConsumerSpan_HasProducerTraceId()
    {
        Guid intakeId;
        ActivityTraceId traceId;
        using (var root = Source.StartActivity("clinician registers intake", ActivityKind.Client))
        {
            root.ShouldNotBeNull();
            traceId = root.TraceId;
            // HttpClient injects `traceparent`; ASP.NET Core continues the trace; Wolverine stamps it on the envelope.
            intakeId = (await fx.RegisterAsync($"trace-{Guid.NewGuid():N}"[..24])).Id;
        }

        var handled = await MessagingFixture.EventuallyAsync(() => fx.HandledAsync(intakeId), h => h.Count > 0, TimeSpan.FromSeconds(30));

        // 1. Inside the consumer's handler, Activity.Current belongs to the producer's trace.
        handled[0].TraceId.ShouldBe(traceId.ToHexString());

        // 2. The trace context is on the wire as a message property (not just in-process AsyncLocal state).
        var wire = await fx.ReadTapAsync("intake-registered", intakeId, TimeSpan.FromSeconds(30));
        var carrier = wire.ApplicationProperties.Where(p => p.Value?.ToString()?.Contains(traceId.ToHexString(), StringComparison.Ordinal) == true).ToList();
        carrier.ShouldNotBeEmpty();

        // 3. The consumer-side Wolverine span is a descendant in the same trace.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var spans = fx.Activities.Stopped.Where(a => a.TraceId == traceId).ToList();
        foreach (var span in spans.OrderBy(s => s.StartTimeUtc))
        {
            output.WriteLine($"{span.StartTimeUtc:HH:mm:ss.fff} [{span.Source.Name}] {span.Kind,-8} {span.DisplayName} span={span.SpanId} parent={span.ParentSpanId}");
        }
        // Producer side: the intake's ASP.NET Core request span and Wolverine's "send" span.
        var request = spans.Single(s => s.Source.Name == "Microsoft.AspNetCore" && s.Kind == ActivityKind.Server);
        spans.ShouldContain(s => s.Source.Name == "Wolverine" && s.Kind == ActivityKind.Producer && s.ParentSpanId == request.SpanId);
        // Consumer side: Wolverine's handler-execution span (named after the message type) is parented
        // to the producer's span id that travelled in the `parent-id` header.
        var handling = spans.Single(s => s.Source.Name == "Wolverine" && s.DisplayName == typeof(Contracts.IntakeRegistered).FullName);
        handling.ParentSpanId.ShouldBe(request.SpanId);
        output.WriteLine($"Carrier property: {string.Join(", ", carrier.Select(p => $"{p.Key}={p.Value}"))}");
    }
}
