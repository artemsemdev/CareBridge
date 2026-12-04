using System.Threading.Channels;
using Azure.Messaging.ServiceBus;
using CareBridge.Bff.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.AccessAudit;

/// <summary>Hands access events to Service Bus (#85). The component tests replace it with a recorder.</summary>
internal interface IAccessEventPublisher
{
    /// <summary>Queues an event without waiting for Service Bus, so the read it audits is never slowed down.</summary>
    /// <param name="accessEvent">The event.</param>
    /// <returns><see langword="false"/> when the event was dropped: the queue is full or auditing is off.</returns>
    bool TryPublish(AccessEvent accessEvent);
}

/// <summary>
/// Sends the access events to the topic <see cref="PatientRecordAccessedContract.Topic"/> from a bounded in-memory queue,
/// in batches, with a plain <see cref="ServiceBusSender"/>: the BFF has no Wolverine and no outbox (ADR-020).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why no outbox.</b> A read changes nothing that an event would have to commit with. The queue decouples the reads
/// from Service Bus: a read never waits for it and never fails because of it. A failed send is retried (the client's
/// own retries, then here with a pause that grows to 30 seconds) until it succeeds, so an outage delays the events
/// rather than losing them. What can be lost: the queued events of a BFF that crashes, and the events that arrive while
/// the queue (<see cref="BffAccessAuditOptions.QueueCapacity"/>) is full. Both are logged and counted
/// (<see cref="AccessAuditMetrics"/>); docs/architecture/audit-log.md, section 7, lists them as known limits.
/// </para>
/// <para>
/// <b>Idempotent downstream.</b> The message id is the event id, and the audit log keeps one record per event id, so a
/// batch resent after a timeout that had in fact succeeded is recorded once.
/// </para>
/// <para>On shutdown it sends what is still queued, for up to 5 seconds.</para>
/// </remarks>
internal sealed partial class ServiceBusAccessEventPublisher : BackgroundService, IAccessEventPublisher
{
    /// <summary>The most events read from the queue for one send.</summary>
    public const int MaxBatchSize = 100;

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DropLogInterval = TimeSpan.FromMinutes(1);

    private readonly BffServiceBus _serviceBus;
    private readonly AccessAuditMetrics _metrics;
    private readonly TimeProvider _clock;
    private readonly ILogger<ServiceBusAccessEventPublisher> _logger;
    private readonly Channel<AccessEvent> _queue;
    private long _lastDropLog = long.MinValue;

    /// <summary>Initializes a new instance of the <see cref="ServiceBusAccessEventPublisher"/> class.</summary>
    /// <param name="serviceBus">The BFF's Service Bus connection, shared with the live updates.</param>
    /// <param name="options">The BFF options: the queue's capacity.</param>
    /// <param name="metrics">The access audit's metrics.</param>
    /// <param name="clock">The clock, for the rate of the drop warnings.</param>
    /// <param name="logger">The logger.</param>
    public ServiceBusAccessEventPublisher(
        BffServiceBus serviceBus,
        IOptions<BffOptions> options,
        AccessAuditMetrics metrics,
        TimeProvider clock,
        ILogger<ServiceBusAccessEventPublisher> logger)
    {
        ArgumentNullException.ThrowIfNull(serviceBus);
        ArgumentNullException.ThrowIfNull(options);

        _serviceBus = serviceBus;
        _metrics = metrics;
        _clock = clock;
        _logger = logger;

        // Wait mode: TryWrite answers false when the queue is full instead of dropping silently.
        _queue = Channel.CreateBounded<AccessEvent>(new BoundedChannelOptions(options.Value.AccessAudit.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
    }

    private bool Enabled => _serviceBus.IsConfigured;

    /// <inheritdoc />
    public bool TryPublish(AccessEvent accessEvent)
    {
        ArgumentNullException.ThrowIfNull(accessEvent);

        if (Enabled && _queue.Writer.TryWrite(accessEvent))
        {
            return true;
        }

        _metrics.Dropped();
        var now = _clock.GetTimestamp();
        var last = Interlocked.Read(ref _lastDropLog);
        if ((last == long.MinValue || _clock.GetElapsedTime(last, now) >= DropLogInterval)
            && Interlocked.CompareExchange(ref _lastDropLog, now, last) == last)
        {
            LogDropped(_logger, Enabled ? "the queue is full" : "access auditing is off");
        }

        return false;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_serviceBus.Client is not { } client)
        {
            LogDisabled(_logger, BffServiceBus.ConnectionName);
            return;
        }

        // The sender only: the client is the BFF's shared connection, which the container disposes.
        await using var sender = client.CreateSender(PatientRecordAccessedContract.Topic);
        LogStarted(_logger, PatientRecordAccessedContract.Topic);

        var pending = new List<AccessEvent>(MaxBatchSize);
        try
        {
            while (await _queue.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                Fill(pending);
                await SendWithRetriesAsync(sender, pending, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await FlushAsync(sender, pending).ConfigureAwait(false);
        }
    }

    private void Fill(List<AccessEvent> pending)
    {
        while (pending.Count < MaxBatchSize && _queue.Reader.TryRead(out var next))
        {
            pending.Add(next);
        }
    }

    private async Task SendWithRetriesAsync(ServiceBusSender sender, List<AccessEvent> pending, CancellationToken stoppingToken)
    {
        var delay = FirstRetryDelay;
        while (pending.Count > 0)
        {
            try
            {
                await SendAsync(sender, pending, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Anything but shutdown is retried: a background service that throws would stop the BFF.
                _metrics.Failed(pending.Count);
                LogSendFailed(_logger, exception, pending.Count, delay);
                await Task.Delay(delay, _clock, stoppingToken).ConfigureAwait(false);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRetryDelay.Ticks));
            }
        }
    }

    /// <summary>Sends the pending events in as few batches as fit, removing each batch once Service Bus accepted it.</summary>
    private async Task SendAsync(ServiceBusSender sender, List<AccessEvent> pending, CancellationToken cancellationToken)
    {
        while (pending.Count > 0)
        {
            using var batch = await sender.CreateMessageBatchAsync(cancellationToken).ConfigureAwait(false);
            var count = 0;
            while (count < pending.Count && batch.TryAddMessage(pending[count].ToServiceBusMessage()))
            {
                count++;
            }

            if (count == 0)
            {
                // Cannot happen with ids and a route key (a few hundred bytes); never retried forever if it did.
                pending.RemoveAt(0);
                _metrics.Dropped();
                LogDropped(_logger, "it does not fit into a Service Bus message");
                continue;
            }

            await sender.SendMessagesAsync(batch, cancellationToken).ConfigureAwait(false);
            pending.RemoveRange(0, count);
            _metrics.Published(count);
        }
    }

    private async Task FlushAsync(ServiceBusSender sender, List<AccessEvent> pending)
    {
        using var timeout = new CancellationTokenSource(ShutdownFlushTimeout);
        try
        {
            Fill(pending);
            while (pending.Count > 0)
            {
                await SendAsync(sender, pending, timeout.Token).ConfigureAwait(false);
                Fill(pending);
            }
        }
        catch (Exception exception) when (exception is ServiceBusException or OperationCanceledException or TimeoutException or UnauthorizedAccessException)
        {
            var lost = pending.Count + _queue.Reader.Count;
            _metrics.Failed(lost);
            LogLostOnShutdown(_logger, exception, lost);
        }
    }

    [LoggerMessage(EventId = 70, Level = LogLevel.Warning, Message = "Access auditing is off: ConnectionStrings:{ConnectionName} is not set.")]
    private static partial void LogDisabled(ILogger logger, string connectionName);

    [LoggerMessage(EventId = 71, Level = LogLevel.Information, Message = "Access auditing: publishing to {Topic}.")]
    private static partial void LogStarted(ILogger logger, string topic);

    [LoggerMessage(EventId = 72, Level = LogLevel.Warning, Message = "Access auditing: access events are being dropped ({Reason}); see the counter carebridge.bff.access_audit.events.")]
    private static partial void LogDropped(ILogger logger, string reason);

    [LoggerMessage(EventId = 73, Level = LogLevel.Warning, Message = "Access auditing: sending {Count} access event(s) failed; retrying in {Delay}.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, int count, TimeSpan delay);

    [LoggerMessage(EventId = 74, Level = LogLevel.Error, Message = "Access auditing: {Count} access event(s) could not be sent before shutdown.")]
    private static partial void LogLostOnShutdown(ILogger logger, Exception exception, int count);
}
