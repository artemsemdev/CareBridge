using System.Collections.Concurrent;
using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A BFF whose tracer provider, the one ServiceDefaults builds, also hands every finished span to a
/// <see cref="SpanRecorder"/> (#301): a span recorded there is one the BFF exports to the dashboard.
/// </summary>
public sealed class LiveTracingHost : BffHost
{
    /// <summary>Gets the spans the BFF's tracer provider has ended.</summary>
    public SpanRecorder Spans { get; } = new();

    /// <summary>Gets the BFF's Service Bus listener; the tests hand it messages as its processors would.</summary>
    internal LiveEventListener Listener => Factory.Services.GetServices<IHostedService>().OfType<LiveEventListener>().Single();

    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services) =>
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(Spans));
}

/// <summary>Keeps the spans a tracer provider ends. Every provider in the test process sees the same sources, so tests filter by trace.</summary>
public sealed class SpanRecorder : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _spans = new();

    /// <summary>The spans of one trace, in the order they ended.</summary>
    /// <param name="traceId">The trace.</param>
    /// <returns>The spans.</returns>
    public IReadOnlyList<Activity> Of(ActivityTraceId traceId) => [.. _spans.Where(span => span.TraceId == traceId)];

    /// <summary>The spans with a tag value, in the order they ended.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The spans.</returns>
    public IReadOnlyList<Activity> WithTag(string tag, string value) =>
        [.. _spans.Where(span => span.GetTagItem(tag) as string == value)];

    /// <inheritdoc />
    public override void OnEnd(Activity data) => _spans.Enqueue(data);
}

/// <summary>A receiver that settles nothing and records the messages it was asked to dead-letter.</summary>
internal sealed class RecordingReceiver : ServiceBusReceiver
{
    /// <summary>Gets the dead-lettered messages, by message id, with their reason.</summary>
    public ConcurrentDictionary<string, string> DeadLettered { get; } = new();

    /// <inheritdoc />
    public override Task DeadLetterMessageAsync(
        ServiceBusReceivedMessage message,
        string deadLetterReason,
        string? deadLetterErrorDescription = null,
        CancellationToken cancellationToken = default)
    {
        DeadLettered[message.MessageId] = deadLetterReason;
        return Task.CompletedTask;
    }
}

/// <summary>Service Bus messages as the BFF's subscriptions deliver them.</summary>
internal static class LiveMessages
{
    /// <summary>A W3C <c>traceparent</c> for a span of a new trace.</summary>
    /// <returns>The span's context and its <c>traceparent</c>.</returns>
    public static (ActivityContext Context, string TraceParent) NewPublisherSpan()
    {
        var context = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        return (context, $"00-{context.TraceId.ToHexString()}-{context.SpanId.ToHexString()}-01");
    }

    /// <summary>The message of an event, with the given application properties.</summary>
    /// <param name="event">The event.</param>
    /// <param name="properties">The application properties, for example Wolverine's <c>parent-id</c>.</param>
    /// <returns>The message.</returns>
    public static ServiceBusReceivedMessage Of(IIntegrationEvent @event, IDictionary<string, object>? properties = null) =>
        ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: LiveEvents.Body(@event),
            messageId: Guid.NewGuid().ToString(),
            subject: LiveEvents.TopicOf(@event.GetType()),
            properties: properties ?? new Dictionary<string, object>(),
            deliveryCount: 1);

    /// <summary>Hands a message to the listener as its processor would.</summary>
    /// <param name="listener">The listener.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="message">The message.</param>
    /// <param name="receiver">The receiver that settles it.</param>
    /// <returns>A task.</returns>
    public static Task HandleAsync(this LiveEventListener listener, string topic, ServiceBusReceivedMessage message, ServiceBusReceiver? receiver = null) =>
        listener.HandleAsync(topic, new ProcessMessageEventArgs(message, receiver ?? new RecordingReceiver(), TestContext.Current.CancellationToken));
}
