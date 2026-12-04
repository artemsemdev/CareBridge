using System.Diagnostics.Metrics;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine.AzureServiceBus;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace CareBridge.BuildingBlocks.Messaging.DeadLetters;

/// <summary>
/// Counts a context's dead letters every <see cref="CareBridgeMessagingOptions.DeadLetterPollInterval"/>, in both places
/// they can be (ADR-016 §3, spike finding F-5): Wolverine's <c>wolverine_dead_letters</c> table, where handler failures
/// land because every listener uses the durable inbox, and the native Service Bus dead-letter queue of every
/// subscription the context listens to, where broker-level failures land.
/// </summary>
/// <remarks>
/// The counts are published as the <see cref="MessagingTelemetry.DeadLettersInstrument"/> gauge, reported by the
/// <c>messaging-dead-letters</c> health check (<c>Degraded</c> while any dead letter exists), and logged as a warning
/// whenever the total grows. All three show up in the Aspire dashboard. A failed count is logged and retried at the
/// next interval; it never stops the host.
/// <para>
/// It peeks through the <see cref="ServiceBusClient"/> of the host's Wolverine transport, not a client of its own: each
/// client is an AMQP connection, and the Service Bus emulator refuses an eleventh one (<c>ConnectionsQuotaExceeded</c>),
/// which the whole local stack, every context and the BFF, would otherwise exceed.
/// </para>
/// </remarks>
internal sealed partial class DeadLetterMonitor : BackgroundService
{
    /// <summary>The most messages counted in one native dead-letter queue.</summary>
    public const int NativeCountCap = 1000;

    private const int PeekBatchSize = 100;

    private readonly IServiceProvider _services;
    private readonly CareBridgeMessagingRegistration _registration;
    private readonly CareBridgeMessagingOptions _options;
    private readonly DeadLetterState _state;
    private readonly TimeProvider _clock;
    private readonly ILogger<DeadLetterMonitor> _logger;
    private int _lastTotal;

    public DeadLetterMonitor(
        IServiceProvider services,
        CareBridgeMessagingRegistration registration,
        CareBridgeMessagingOptions options,
        DeadLetterState state,
        TimeProvider clock,
        IMeterFactory meterFactory,
        ILogger<DeadLetterMonitor> logger)
    {
        _services = services;
        _registration = registration;
        _options = options;
        _state = state;
        _clock = clock;
        _logger = logger;

        var meter = meterFactory.Create(MessagingTelemetry.MeterName);
        meter.CreateObservableGauge(
            MessagingTelemetry.DeadLettersInstrument,
            Observe,
            unit: "{message}",
            description: "Dead-lettered messages that are not yet replayed or discarded, by store.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.DeadLetterPollInterval, _clock);
        do
        {
            try
            {
                await CountAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Monitoring must never stop the host; the next interval tries again.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogCountFailed(exception, _registration.ContextName);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task CountAsync(CancellationToken cancellationToken)
    {
        var store = _services.GetRequiredService<IMessageStore>();
        var persisted = await store.Admin.FetchCountsAsync().ConfigureAwait(false);

        var native = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (topic, subscription) in _registration.Subscriptions)
        {
            native[$"{topic}/{subscription}"] = await CountNativeAsync(topic, subscription, cancellationToken).ConfigureAwait(false);
        }

        var counts = new DeadLetterCounts(_clock.GetUtcNow(), persisted.DeadLetter, native);
        _state.Update(counts);

        if (counts.Total > _lastTotal)
        {
            LogDeadLettersGrew(_registration.ContextName, counts.Wolverine, counts.ServiceBus.Values.Sum());
        }

        _lastTotal = counts.Total;
    }

    private async Task<int> CountNativeAsync(string topic, string subscription, CancellationToken cancellationToken)
    {
        // Wolverine's transport owns the client and disposes it when the host stops.
        var client = _services.GetRequiredService<IWolverineRuntime>().Options.Transports
            .GetOrCreate<AzureServiceBusTransport>().BusClient;
        var receiver = client.CreateReceiver(topic, subscription, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        await using (receiver.ConfigureAwait(false))
        {
            var count = 0;
            long? fromSequenceNumber = null;
            while (count < NativeCountCap)
            {
                // Peeking needs only the Listen right (Data Receiver role) and does not lock or remove messages.
                var batch = await receiver.PeekMessagesAsync(PeekBatchSize, fromSequenceNumber, cancellationToken).ConfigureAwait(false);
                if (batch.Count == 0)
                {
                    break;
                }

                count += batch.Count;
                fromSequenceNumber = batch[^1].SequenceNumber + 1;
            }

            return Math.Min(count, NativeCountCap);
        }
    }

    private IEnumerable<Measurement<int>> Observe()
    {
        if (_state.Latest is not { } counts)
        {
            yield break;
        }

        yield return new Measurement<int>(counts.Wolverine, new KeyValuePair<string, object?>(MessagingTelemetry.StoreTag, MessagingTelemetry.WolverineStore));
        foreach (var (subscription, count) in counts.ServiceBus)
        {
            yield return new Measurement<int>(
                count,
                new KeyValuePair<string, object?>(MessagingTelemetry.StoreTag, MessagingTelemetry.ServiceBusStore),
                new KeyValuePair<string, object?>(MessagingTelemetry.SubscriptionTag, subscription));
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Context}: dead letters grew to {Wolverine} in the Wolverine dead-letter table and {ServiceBus} in Service "
            + "Bus dead-letter queues. Inspect and replay or discard them (docs/developer/messaging.md, \"Dead letters\").")]
    private partial void LogDeadLettersGrew(string context, int wolverine, int serviceBus);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Context}: counting dead letters failed; trying again at the next interval")]
    private partial void LogCountFailed(Exception exception, string context);
}
