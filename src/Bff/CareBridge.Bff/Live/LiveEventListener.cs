using System.Text.Json;
using Azure.Core;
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
/// <c>ConnectionStrings:messaging</c> decides how to connect, as in the messaging building block: a connection string
/// (the emulator) as it is, a namespace (Azure) with the host's <see cref="TokenCredential"/>, the BFF's managed identity
/// with the Azure Service Bus Data Receiver role only. Without the setting the BFF runs without live updates (the
/// component tests): the hub works, nothing feeds it.
/// </para>
/// </remarks>
/// <param name="services">The services, for the credential.</param>
/// <param name="configuration">The configuration.</param>
/// <param name="dispatcher">The dispatcher.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class LiveEventListener(
    IServiceProvider services,
    IConfiguration configuration,
    LiveEventDispatcher dispatcher,
    ILogger<LiveEventListener> logger) : IHostedService, IAsyncDisposable
{
    /// <summary>The connection name of the Service Bus namespace: the AppHost resource name.</summary>
    public const string ConnectionName = "messaging";

    private readonly List<ServiceBusProcessor> _processors = [];
    private ServiceBusClient? _client;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var connection = configuration.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(connection))
        {
            LogDisabled(logger, ConnectionName);
            return;
        }

        _client = CreateClient(connection);
        foreach (var topic in LiveEventTopics.All)
        {
            var processor = _client.CreateProcessor(topic, LiveEventTopics.Subscription, new ServiceBusProcessorOptions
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
        foreach (var processor in _processors)
        {
            await processor.DisposeAsync().ConfigureAwait(false);
        }

        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleAsync(string topic, ProcessMessageEventArgs args)
    {
        try
        {
            await dispatcher.DispatchAsync(topic, args.Message.Body, args.CancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            LogMalformed(logger, exception, topic, args.Message.MessageId);
            await args.DeadLetterMessageAsync(
                args.Message,
                deadLetterReason: "MalformedEvent",
                deadLetterErrorDescription: "The BFF could not read the fields it pushes.",
                cancellationToken: args.CancellationToken).ConfigureAwait(false);
        }
    }

    private ServiceBusClient CreateClient(string connection)
    {
        var options = new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpTcp };
        if (connection.Contains("Endpoint=", StringComparison.OrdinalIgnoreCase))
        {
            return new ServiceBusClient(connection, options);
        }

        // Azure: what Aspire publishes is the namespace's endpoint, https://<name>.servicebus.windows.net:443/.
        var host = Uri.TryCreate(connection, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
            ? uri.Host
            : connection.Trim().TrimEnd('/');
        return new ServiceBusClient(host, services.GetRequiredService<TokenCredential>(), options);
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
