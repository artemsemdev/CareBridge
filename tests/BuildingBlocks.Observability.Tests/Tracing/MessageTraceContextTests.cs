using System.Diagnostics;
using System.Text;
using CareBridge.BuildingBlocks.Observability.Tracing;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

namespace BuildingBlocks.Observability.Tests.Tracing;

/// <summary>Writing and reading the W3C trace context in message headers.</summary>
public sealed class MessageTraceContextTests
{
    private static readonly ActivityTraceId TraceId = ActivityTraceId.CreateFromString("4bf92f3577b34da6a3ce929d0e0e4736");
    private static readonly ActivitySpanId SpanId = ActivitySpanId.CreateFromString("00f067aa0ba902b7");

    private static readonly TextMapPropagator TraceContext = new TraceContextPropagator();

    [Fact]
    public void Inject_WritesTheW3CTraceParentHeader()
    {
        var headers = new Dictionary<string, object?>();

        MessageTraceContext.Inject(new ActivityContext(TraceId, SpanId, ActivityTraceFlags.Recorded), headers, TraceContext);

        headers[MessageTraceContext.TraceParentHeader].ShouldBe("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");
    }

    [Fact]
    public void Inject_NotSampled_WritesFlagsZero()
    {
        var headers = new Dictionary<string, object?>();

        MessageTraceContext.Inject(new ActivityContext(TraceId, SpanId, ActivityTraceFlags.None), headers, TraceContext);

        headers[MessageTraceContext.TraceParentHeader].ShouldBe("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-00");
    }

    [Fact]
    public void Inject_WritesTheTraceState()
    {
        var headers = new Dictionary<string, object?>();

        MessageTraceContext.Inject(new ActivityContext(TraceId, SpanId, ActivityTraceFlags.Recorded, "carebridge=t61rcWkgMzE"), headers, TraceContext);

        headers[MessageTraceContext.TraceStateHeader].ShouldBe("carebridge=t61rcWkgMzE");
    }

    [Fact]
    public void Inject_WithoutAContext_WritesNothing()
    {
        var headers = new Dictionary<string, object?> { ["correlation-id"] = "c-1" };

        MessageTraceContext.Inject(default, headers, TraceContext);

        headers.Keys.ShouldBe(["correlation-id"]);
    }

    [Fact]
    public void Inject_KeepsOtherHeaders()
    {
        var headers = new Dictionary<string, object?> { ["event-type"] = "CaseCreated" };

        MessageTraceContext.Inject(new ActivityContext(TraceId, SpanId, ActivityTraceFlags.Recorded), headers, TraceContext);

        headers["event-type"].ShouldBe("CaseCreated");
        headers.ShouldContainKey(MessageTraceContext.TraceParentHeader);
    }

    [Fact]
    public void Extract_ReadsAStringHeader_AsARemoteParent()
    {
        var headers = new Dictionary<string, object?>
        {
            [MessageTraceContext.TraceParentHeader] = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
        };

        var context = MessageTraceContext.Extract(headers, TraceContext).ActivityContext;

        context.TraceId.ShouldBe(TraceId);
        context.SpanId.ShouldBe(SpanId);
        context.TraceFlags.ShouldBe(ActivityTraceFlags.Recorded);
        context.IsRemote.ShouldBeTrue();
    }

    [Fact]
    public void Extract_ReadsAUtf8ByteArrayHeader_AsRabbitMqDeliversIt()
    {
        var headers = new Dictionary<string, object?>
        {
            [MessageTraceContext.TraceParentHeader] = Encoding.UTF8.GetBytes("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"),
            [MessageTraceContext.TraceStateHeader] = Encoding.UTF8.GetBytes("carebridge=t61rcWkgMzE"),
        };

        var context = MessageTraceContext.Extract(headers, TraceContext).ActivityContext;

        context.TraceId.ShouldBe(TraceId);
        context.SpanId.ShouldBe(SpanId);
        context.TraceState.ShouldBe("carebridge=t61rcWkgMzE");
    }

    [Fact]
    public void Extract_WithoutTraceContext_ReturnsDefault()
    {
        Dictionary<string, object?>?[] cases =
        [
            null,
            new Dictionary<string, object?>(),
            new Dictionary<string, object?> { ["correlation-id"] = "c-1" },
            new Dictionary<string, object?> { [MessageTraceContext.TraceParentHeader] = null },
        ];

        foreach (var headers in cases)
        {
            MessageTraceContext.Extract(headers, TraceContext).ActivityContext.ShouldBe(default);
        }
    }

    [Fact]
    public void Extract_MalformedTraceParent_ReturnsDefault()
    {
        var headers = new Dictionary<string, object?> { [MessageTraceContext.TraceParentHeader] = "not-a-traceparent" };

        MessageTraceContext.Extract(headers, TraceContext).ActivityContext.ShouldBe(default);
    }

    [Fact]
    public void InjectThenExtract_RoundTripsTheContextAndBaggage()
    {
        var propagator = new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]);
        var sent = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        var headers = new Dictionary<string, object?>();

        Baggage.Current = Baggage.Create(new Dictionary<string, string> { ["carebridge.tenant"] = "demo" });
        try
        {
            MessageTraceContext.Inject(sent, headers, propagator);
        }
        finally
        {
            Baggage.Current = default;
        }

        var received = MessageTraceContext.Extract(headers, propagator);

        received.ActivityContext.TraceId.ShouldBe(sent.TraceId);
        received.ActivityContext.SpanId.ShouldBe(sent.SpanId);
        received.Baggage.GetBaggage("carebridge.tenant").ShouldBe("demo");
    }

    [Fact]
    public void Inject_NullHeaders_Throws()
    {
        Should.Throw<ArgumentNullException>(() => MessageTraceContext.Inject(default, null!, TraceContext));
    }
}
