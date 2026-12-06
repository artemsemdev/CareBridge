using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CareBridge.Bff.Live;

/// <summary>
/// Reads the BFF's subscriptions (<see cref="LiveEventTopics.Subscription"/>) on the topics of
/// <see cref="LiveEventTopics.All"/> and hands each message to <see cref="LiveEventDispatcher"/> (#81).
/// </summary>
/// <remarks>
/// <para>
/// A plain <see cref="ServiceBusProcessor"/> per topic, not Wolverine with a durable inbox: a push is a hint to re-read,
/// not data. A lost push costs nothing that the SPA does not already repair: it invalidates everything when it
/// reconnects, and its queries keep a safety-net poll. A duplicate push costs one extra re-read. So the BFF keeps no
/// inbox table, no outbox, no generated handler code and no Wolverine at all (docs/decisions/020-live-updates-signalr-in-the-bff.md).
/// </para>
/// <para>
/// Peek-lock with auto-complete: a message is completed once its pushes are sent, and abandoned (redelivered by Service
/// Bus) if sending throws. A malformed body is dead-lettered at once, where the subscription's dead-letter count shows it.
/// One message at a time per topic keeps the pushes of one topic in order.
/// </para>
/// <para>
/// Each message is a consumer span in the trace of the span that published the event, with a span per push under it
/// (<see cref="LiveTracing"/>, #301). The Azure SDK's own processor spans stay off, as in the contexts.
/// </para>
/// <para>
/// The processors use the BFF's one Service Bus connection (<see cref="BffServiceBus"/>). Without
/// <c>ConnectionStrings:messaging</c> the BFF runs without live updates (the component tests): the hub works, nothing
/// feeds it.
/// </para>
/// </remarks>
/// <param name="serviceBus">The BFF's Service Bus connection.</param>
/// <param name="dispatcher">The dispatcher.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class LiveEventListener(
    BffServiceBus serviceBus,
    LiveEventDispatcher dispatcher,
    ILogger<LiveEventListener> logger) : IHostedService, IAsyncDisposable
{
    /// <summary>The connection name of the Service Bus namespace: the AppHost resource name.</summary>
    public const string ConnectionName = BffServiceBus.ConnectionName;

    private readonly List<ServiceBusProcessor> _processors = [];

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (serviceBus.Client is not { } client)
        {
            LogDisabled(logger, ConnectionName);
            return;
        }

        foreach (var topic in LiveEventTopics.All)
        {
            var processor = client.CreateProcessor(topic, LiveEventTopics.Subscription, new ServiceBusProcessorOptions
            {
                AutoCompleteMessages = true,
                MaxConcurrentCalls = 1,
                PrefetchCount = 10,
                ReceiveMode = ServiceBusReceiveMode.PeekLock,
            });
            processor.ProcessMessageAsync += args => HandleAsync(topic, args);
            processor.ProcessErrorAsync += args =>
            {
                LogReceiveFailed(logger, args.Exception, topic, args.ErrorSource.ToString());
                return Task.CompletedTask;
            };
            _processors.Add(processor);
        }

        // StartProcessingAsync returns once the receive loops run; a namespace that is not reachable yet is retried by
        // the processor and reported through ProcessErrorAsync, so it never stops the BFF.
        foreach (var processor in _processors)
        {
            await processor.StartProcessingAsync(cancellationToken).ConfigureAwait(false);
        }

        LogStarted(logger, _processors.Count, LiveEventTopics.Subscription);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var processor in _processors)
        {
            await processor.StopProcessingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // The processors only: the client is the BFF's shared connection, which the container disposes.
        foreach (var processor in _processors)
        {
            await processor.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Handles one message in a consumer span that continues the publisher's trace (<see cref="LiveTracing"/>).</summary>
    /// <param name="topic">The topic the message came from.</param>
    /// <param name="args">The processor's arguments: the message and its settlement.</param>
    /// <returns>A task.</returns>
    internal async Task HandleAsync(string topic, ProcessMessageEventArgs args)
    {
        // The span's parent is the message's trace context, never what happens to be current in the processor's receive
        // loop. An async method: the change does not leak out of it.
        Activity.Current = null;
        using var activity = LiveTracing.StartProcess(topic, args.Message);
        try
        {
            var pushes = await dispatcher.DispatchAsync(topic, args.Message.Body, args.CancellationToken).ConfigureAwait(false);
            activity?.SetTag(LiveTracing.PushesTag, pushes);
        }
        catch (JsonException exception)
        {
            LiveTracing.RecordFailure(activity, exception);
            LogMalformed(logger, exception, topic, args.Message.MessageId);
            await args.DeadLetterMessageAsync(
                args.Message,
                deadLetterReason: "MalformedEvent",
                deadLetterErrorDescription: "The BFF could not read the fields it pushes.",
                cancellationToken: args.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Abandoned by the processor and redelivered; the span records that this delivery failed.
            LiveTracing.RecordFailure(activity, exception);
            throw;
        }
    }

    [LoggerMessage(EventId = 61, Level = LogLevel.Information, Message = "Live updates are off: ConnectionStrings:{ConnectionName} is not set.")]
    private static partial void LogDisabled(ILogger logger, string connectionName);

    [LoggerMessage(EventId = 62, Level = LogLevel.Information, Message = "Live updates: listening on {Count} topics, subscription '{Subscription}'.")]
    private static partial void LogStarted(ILogger logger, int count, string subscription);

    [LoggerMessage(EventId = 63, Level = LogLevel.Warning, Message = "Live updates: receiving from {Topic} failed ({Source}).")]
    private static partial void LogReceiveFailed(ILogger logger, Exception exception, string topic, string source);

    [LoggerMessage(EventId = 64, Level = LogLevel.Warning, Message = "Live updates: a malformed message {MessageId} on {Topic} was dead-lettered.")]
    private static partial void LogMalformed(ILogger logger, Exception exception, string topic, string messageId);
}
