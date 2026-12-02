using System.Diagnostics;
using CareBridge.BuildingBlocks.Observability.Tracing;

namespace CareBridge.Shared.Infrastructure.Eventing;

/// <summary>
/// Producer and consumer spans for the legacy RabbitMQ event bus (#42, fixes F8). The publisher writes the W3C trace
/// context into the message headers and the consumer continues it, so one trace runs from the HTTP request through
/// RabbitMQ into every handler, and through the events those handlers publish in turn.
/// </summary>
/// <remarks>
/// Spans follow the OpenTelemetry messaging conventions (span kinds Producer and Consumer, <c>messaging.*</c>
/// attributes). They carry ids, the exchange, the routing key and the queue, never the message body. ServiceDefaults
/// registers the source through the <c>CareBridge.*</c> wildcard. RabbitMQ.Client 7 has its own instrumentation
/// (<c>RabbitMQ.Client.Publisher</c>/<c>Subscriber</c>), which stays off because nothing registers those sources.
/// </remarks>
public static class RabbitMqTelemetry
{
    /// <summary>The <see cref="ActivitySource"/> name of the legacy RabbitMQ spans.</summary>
    public const string ActivitySourceName = "CareBridge.Legacy.RabbitMQ";

    private const string PublishOperation = "publish";
    private const string ProcessOperation = "process";

    private static readonly ActivitySource Source = new(ActivitySourceName);

    /// <summary>
    /// Starts the producer span of a publish and writes the trace context into <paramref name="headers"/>. When nobody
    /// listens to the source, the caller's context (for example the HTTP request span) is propagated instead.
    /// </summary>
    /// <returns>The span, or <see langword="null"/> when the source is not sampled.</returns>
    public static Activity? StartPublish(
        string exchange,
        string routingKey,
        string messageId,
        string? correlationId,
        int bodySize,
        BrokerEndpoint broker,
        IDictionary<string, object?> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        var destination = $"{exchange}:{routingKey}";
        var activity = Source.StartActivity($"{PublishOperation} {destination}", ActivityKind.Producer);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag(MessagingAttributes.System, MessagingAttributes.Systems.RabbitMq);
            activity.SetTag(MessagingAttributes.OperationType, MessagingAttributes.OperationTypes.Send);
            activity.SetTag(MessagingAttributes.OperationName, PublishOperation);
            activity.SetTag(MessagingAttributes.DestinationName, destination);
            activity.SetTag(MessagingAttributes.RabbitMqRoutingKey, routingKey);
            activity.SetTag(MessagingAttributes.MessageId, messageId);
            SetConversationId(activity, correlationId);
            activity.SetTag(MessagingAttributes.BodySize, bodySize);
            activity.SetTag(MessagingAttributes.ServerAddress, broker.Host);
            activity.SetTag(MessagingAttributes.ServerPort, broker.Port);
        }

        MessageTraceContext.Inject((activity ?? Activity.Current)?.Context ?? default, headers);
        return activity;
    }

    /// <summary>
    /// Starts the consumer span that processes a delivery, as a child of the producer span whose context the message
    /// carries. A message without trace context starts a new trace.
    /// </summary>
    /// <returns>The span, or <see langword="null"/> when the source is not sampled.</returns>
    public static Activity? StartProcess(
        string exchange,
        string routingKey,
        string queue,
        string? messageId,
        string? correlationId,
        ulong deliveryTag,
        int bodySize,
        BrokerEndpoint broker,
        IDictionary<string, object?>? headers)
    {
        var parent = MessageTraceContext.Extract(headers);
        OpenTelemetry.Baggage.Current = parent.Baggage;

        // A delivery belongs to the trace in its headers or to a new one, never to whatever span happened to be current
        // on the consumer's dispatch loop.
        Activity.Current = null;

        var destination = $"{exchange}:{routingKey}:{queue}";
        var activity = Source.StartActivity($"{ProcessOperation} {destination}", ActivityKind.Consumer, parent.ActivityContext);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag(MessagingAttributes.System, MessagingAttributes.Systems.RabbitMq);
            activity.SetTag(MessagingAttributes.OperationType, MessagingAttributes.OperationTypes.Process);
            activity.SetTag(MessagingAttributes.OperationName, ProcessOperation);
            activity.SetTag(MessagingAttributes.DestinationName, destination);
            activity.SetTag(MessagingAttributes.ConsumerGroupName, queue);
            activity.SetTag(MessagingAttributes.RabbitMqRoutingKey, routingKey);
            activity.SetTag(MessagingAttributes.RabbitMqDeliveryTag, (long)deliveryTag);
            if (!string.IsNullOrEmpty(messageId))
            {
                activity.SetTag(MessagingAttributes.MessageId, messageId);
            }

            SetConversationId(activity, correlationId);
            activity.SetTag(MessagingAttributes.BodySize, bodySize);
            activity.SetTag(MessagingAttributes.ServerAddress, broker.Host);
            activity.SetTag(MessagingAttributes.ServerPort, broker.Port);
        }

        return activity;
    }

    /// <summary>
    /// Marks a span as failed with the exception type only. Exception messages can contain data from the message or the
    /// database, so they go to the logs (with the stack trace), never into span attributes.
    /// </summary>
    public static void RecordFailure(Activity? activity, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (activity is null)
        {
            return;
        }

        var type = exception.GetType().FullName ?? exception.GetType().Name;
        activity.SetTag(MessagingAttributes.ErrorType, type);
        activity.SetStatus(ActivityStatusCode.Error, type);
    }

    private static void SetConversationId(Activity activity, string? correlationId)
    {
        if (!string.IsNullOrEmpty(correlationId))
        {
            activity.SetTag(MessagingAttributes.ConversationId, correlationId);
        }
    }
}

/// <summary>The broker a connection talks to, for the <c>server.address</c> and <c>server.port</c> span attributes.</summary>
public readonly record struct BrokerEndpoint(string Host, int Port);
