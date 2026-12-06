using System.Diagnostics;
using Azure.Messaging.ServiceBus;

namespace CareBridge.Bff.Live;

/// <summary>
/// The spans of the live relay (#301): a consumer span for every integration event the BFF receives, in the trace of
/// the span that published the event, and a producer span under it for every SignalR push. The source is named
/// <c>CareBridge.Bff.Live</c>, so ServiceDefaults' <c>CareBridge.*</c> registration exports it with no wiring of its own.
/// </summary>
/// <remarks>
/// <para>
/// The trace context is read from the message's application properties, first match wins:
/// <list type="number">
/// <item><description>
/// <c>parent-id</c>: Wolverine writes the W3C <c>traceparent</c> of the span that published the event (the request or the
/// handler) when the event enters the outbox. The contexts' own handlers continue the same span, so the BFF's span sits
/// next to theirs.
/// </description></item>
/// <item><description><c>traceparent</c> and <c>tracestate</c>, written by the Azure SDK when its own tracing is on.</description></item>
/// <item><description><c>Diagnostic-Id</c>, the Azure SDK's older property, when it holds a W3C id.</description></item>
/// </list>
/// The Azure SDK fills in <c>Diagnostic-Id</c> from whatever span is current when Wolverine's background sender adds the
/// message to a batch, which need not be the publisher's, so Wolverine's property comes first. A message without any of
/// them starts a new trace.
/// </para>
/// <para>
/// No PHI and no user: the spans carry the topic, the message id, the client method and the audience. A role group is
/// named (<c>role:CareCoordinator</c>); a user's group only by its kind (<see cref="LiveGroups.Audience"/>). Payloads and
/// exception messages are never recorded.
/// </para>
/// </remarks>
public static class LiveTracing
{
    /// <summary>The <see cref="ActivitySource"/> of the live relay, the same name as its meter.</summary>
    public const string ActivitySourceName = LiveEventDispatcher.MeterName;

    /// <summary>Wolverine's application property with the publisher's W3C <c>traceparent</c>.</summary>
    public const string WolverineParentIdProperty = "parent-id";

    /// <summary>The W3C <c>traceparent</c> application property.</summary>
    public const string TraceParentProperty = "traceparent";

    /// <summary>The W3C <c>tracestate</c> application property, read with <see cref="TraceParentProperty"/>.</summary>
    public const string TraceStateProperty = "tracestate";

    /// <summary>The Azure SDK's <c>Diagnostic-Id</c> application property.</summary>
    public const string DiagnosticIdProperty = "Diagnostic-Id";

    /// <summary>The push span's client method, as on the push counter (<see cref="LiveMethods"/>).</summary>
    public const string MethodTag = "carebridge.live.method";

    /// <summary>The push span's audience: its groups, without users (<see cref="LiveGroups.Audience"/>).</summary>
    public const string AudienceTag = "carebridge.live.audience";

    /// <summary>The number of groups a push was sent to.</summary>
    public const string GroupCountTag = "carebridge.live.group_count";

    /// <summary>The number of pushes an event caused, on the consumer span.</summary>
    public const string PushesTag = "carebridge.live.pushes";

    private const string MessagingSystem = "servicebus";
    private const string ProcessOperation = "process";

    private static readonly ActivitySource Source = new(ActivitySourceName);

    /// <summary>The trace context a message carries (see the remarks for which property is read).</summary>
    /// <param name="properties">The message's application properties.</param>
    /// <returns>The remote parent, or <see langword="default"/> when the message carries none.</returns>
    public static ActivityContext ParentOf(IReadOnlyDictionary<string, object> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        if (TryParse(properties, WolverineParentIdProperty, traceState: null, out var parent)
            || TryParse(properties, TraceParentProperty, Read(properties, TraceStateProperty), out parent)
            || TryParse(properties, DiagnosticIdProperty, traceState: null, out parent))
        {
            return parent;
        }

        return default;
    }

    /// <summary>Starts the consumer span of one message: <c>process &lt;topic&gt;</c>, a child of the publisher's span.</summary>
    /// <param name="topic">The topic the message came from.</param>
    /// <param name="message">The message.</param>
    /// <returns>The span, or <see langword="null"/> when nothing listens.</returns>
    internal static Activity? StartProcess(string topic, ServiceBusReceivedMessage message)
    {
        // OpenTelemetry's messaging conventions: the operation and the destination, a fixed set of names.
        var activity = Source.StartActivity($"{ProcessOperation} {topic}", ActivityKind.Consumer, ParentOf(message.ApplicationProperties));
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag("messaging.system", MessagingSystem);
            activity.SetTag("messaging.operation.type", ProcessOperation);
            activity.SetTag("messaging.operation.name", ProcessOperation);
            activity.SetTag("messaging.destination.name", topic);
            activity.SetTag("messaging.destination.subscription.name", LiveEventTopics.Subscription);
            activity.SetTag("messaging.message.id", message.MessageId);
            activity.SetTag("messaging.servicebus.message.delivery_count", message.DeliveryCount);
        }

        return activity;
    }

    /// <summary>Starts the span of one push: <c>push &lt;method&gt;</c>, a child of the current (consumer) span.</summary>
    /// <param name="push">The push.</param>
    /// <returns>The span, or <see langword="null"/> when nothing listens.</returns>
    internal static Activity? StartPush(LivePush push)
    {
        var activity = Source.StartActivity($"push {push.Method}", ActivityKind.Producer);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag(MethodTag, push.Method);
            activity.SetTag(AudienceTag, push.Groups.Select(LiveGroups.Audience).Distinct(StringComparer.Ordinal).ToArray());
            activity.SetTag(GroupCountTag, push.Groups.Count);
        }

        return activity;
    }

    /// <summary>Marks a span as failed with the exception's type, never its message.</summary>
    /// <param name="activity">The span, if any.</param>
    /// <param name="exception">The exception.</param>
    internal static void RecordFailure(Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        var type = exception.GetType().FullName ?? exception.GetType().Name;
        activity.SetStatus(ActivityStatusCode.Error, type);
        activity.SetTag("error.type", type);
    }

    private static bool TryParse(IReadOnlyDictionary<string, object> properties, string name, string? traceState, out ActivityContext context)
    {
        context = default;
        return Read(properties, name) is { Length: > 0 } value
            && ActivityContext.TryParse(value, traceState, isRemote: true, out context);
    }

    private static string? Read(IReadOnlyDictionary<string, object> properties, string name) =>
        properties.TryGetValue(name, out var value) ? value as string : null;
}
