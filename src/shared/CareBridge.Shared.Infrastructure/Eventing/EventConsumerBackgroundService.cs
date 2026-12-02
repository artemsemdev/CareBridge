using System.Reflection;
using System.Text;
using System.Text.Json;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace CareBridge.Shared.Infrastructure.Eventing;

// Security: RabbitMQ credentials loaded from configuration (env var or Key Vault in production).
// Audit: Event consumers process domain events that create audit trail entries.
// Messages carry correlation metadata for distributed tracing — not user tokens.
// Tracing: each delivery is processed in a consumer span parented to the publisher's span (#42).
// Errors (#168): a failed delivery is retried through the queue's retry queue, up to MaxAttempts attempts in total,
// then moved to the queue's dead-letter queue (EventBusTopology). It is never requeued in place or re-published to the
// topic exchange.
public partial class EventConsumerBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<EventConsumerBackgroundService> _logger;
    private readonly MessagingMetrics _metrics;
    private readonly string _queueName;
    private readonly string _retryQueueName;
    private readonly string[] _routingKeys;
    private readonly Dictionary<string, Type> _eventTypeMap;
    private readonly int _maxAttempts;
    private readonly TimeSpan _retryDelay;
    private IConnection? _connection;
    private IChannel? _channel;
    private IChannel? _publishChannel;

    public EventConsumerBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<EventConsumerBackgroundService> logger,
        MessagingMetrics metrics,
        EventConsumerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.QueueName, "EventConsumerOptions.QueueName");
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxAttempts, 1, "EventConsumerOptions.MaxAttempts");
        ArgumentOutOfRangeException.ThrowIfLessThan(options.RetryDelay, TimeSpan.Zero, "EventConsumerOptions.RetryDelay");

        _serviceProvider = serviceProvider;
        _logger = logger;
        _metrics = metrics;
        _queueName = options.QueueName;
        _retryQueueName = EventBusTopology.RetryQueueName(options.QueueName);
        _routingKeys = options.RoutingKeys;
        _eventTypeMap = options.EventTypeMap;
        _maxAttempts = options.MaxAttempts;
        _retryDelay = options.RetryDelay;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _serviceProvider.GetRequiredService<IConfiguration>()["RabbitMQ:Host"] ?? "localhost",
            Port = int.Parse(_serviceProvider.GetRequiredService<IConfiguration>()["RabbitMQ:Port"] ?? "5672"),
            UserName = _serviceProvider.GetRequiredService<IConfiguration>()["RabbitMQ:User"] ?? "guest",
            Password = _serviceProvider.GetRequiredService<IConfiguration>()["RabbitMQ:Password"] ?? "guest"
        };
        var broker = new BrokerEndpoint(factory.HostName, factory.Port);

        _connection = await factory.CreateConnectionAsync(stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        // Retry and dead-letter copies go through their own channel with publisher confirms: the delivery is acked only
        // after the broker has taken the copy, and an unroutable copy (mandatory) fails instead of being dropped.
        _publishChannel = await CreatePublishChannelAsync(_connection, stoppingToken);

        await DeclareTopologyAsync(_channel, stoppingToken);

        await _channel.BasicQosAsync(0, 10, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, ea) => HandleDeliveryAsync(ea, broker, stoppingToken);

        await _channel.BasicConsumeAsync(_queueName, false, consumer, stoppingToken);

        LogConsumerStarted(_logger, _queueName, _routingKeys);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// Declares the topic exchange, the queue and its bindings, and the retry and dead-letter queues of the queue. The
    /// main queue keeps its v0.6 arguments (none), so a broker that already has it accepts the declaration.
    /// </summary>
    private async Task DeclareTopologyAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(EventBusTopology.ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(_queueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);

        foreach (var routingKey in _routingKeys)
        {
            await channel.QueueBindAsync(_queueName, EventBusTopology.ExchangeName, routingKey, cancellationToken: ct);
        }

        // A copy waits in the retry queue for its per-message TTL (RetryDelay); the broker then dead-letters it through
        // the default exchange back to the main queue, behind the messages that arrived meanwhile.
        await channel.QueueDeclareAsync(
            _retryQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = _queueName,
            },
            cancellationToken: ct);

        var deadLetterQueue = EventBusTopology.DeadLetterQueueName(_queueName);
        await channel.ExchangeDeclareAsync(EventBusTopology.DeadLetterExchangeName, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(deadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(deadLetterQueue, EventBusTopology.DeadLetterExchangeName, _queueName, cancellationToken: ct);
    }

    private async Task HandleDeliveryAsync(BasicDeliverEventArgs ea, BrokerEndpoint broker, CancellationToken stoppingToken)
    {
        var properties = ea.BasicProperties;
        var correlationId = properties.CorrelationId ?? string.Empty;
        var messageId = properties.MessageId ?? string.Empty;
        var (exchange, routingKey) = RetryEnvelope.GetOriginalDestination(ea.Exchange, ea.RoutingKey, properties.Headers);
        var attempt = RetryEnvelope.GetAttempt(properties.Headers);

        // The span covers handling and the acknowledgement; it continues the publisher's trace, on every attempt.
        using var activity = RabbitMqTelemetry.StartProcess(
            exchange, routingKey, _queueName, properties.MessageId, correlationId,
            ea.DeliveryTag, ea.Body.Length, broker, properties.Headers);
        using var logScope = _logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        Exception? failure = null;
        try
        {
            await ProcessMessageAsync(routingKey, ea.Body, correlationId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: not an attempt. The delivery stays unacknowledged and the broker requeues it when the
            // channel closes.
            return;
        }
        catch (Exception ex)
        {
            failure = ex;
            RabbitMqTelemetry.RecordFailure(activity, ex);
            LogAttemptFailed(_logger, ex, routingKey, messageId, _queueName, attempt, _maxAttempts);
        }

        try
        {
            if (failure is not null)
            {
                await RetryOrDeadLetterAsync(ea, exchange, routingKey, messageId, attempt, failure, stoppingToken);
            }

            await _channel!.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down before the delivery was settled: the broker requeues it when the channel closes.
        }
        catch (Exception ex)
        {
            // The copy could not be published or the delivery not acknowledged (for example the broker went away).
            // Requeue the delivery as it is: the next delivery repeats the same attempt.
            LogSettlementFailed(_logger, ex, routingKey, messageId, _queueName);
            await TryRequeueAsync(ea.DeliveryTag);
        }
    }

    private async Task RetryOrDeadLetterAsync(
        BasicDeliverEventArgs ea,
        string exchange,
        string routingKey,
        string messageId,
        int attempt,
        Exception failure,
        CancellationToken ct)
    {
        if (attempt < _maxAttempts)
        {
            var retry = RetryEnvelope.ForRetry(ea.BasicProperties, exchange, routingKey, attempt, _retryDelay);
            var retryChannel = await GetPublishChannelAsync(ct);
            await retryChannel.BasicPublishAsync(string.Empty, _retryQueueName, mandatory: true, retry, ea.Body, ct);
            LogRetryScheduled(_logger, routingKey, messageId, _queueName, attempt + 1, _maxAttempts, _retryDelay);
            return;
        }

        var deadLetter = RetryEnvelope.ForDeadLetter(ea.BasicProperties, exchange, routingKey, attempt, failure);
        var deadLetterChannel = await GetPublishChannelAsync(ct);
        await deadLetterChannel.BasicPublishAsync(EventBusTopology.DeadLetterExchangeName, _queueName, mandatory: true, deadLetter, ea.Body, ct);
        _metrics.MessageDeadLettered();
        LogDeadLettered(_logger, routingKey, messageId, _queueName, attempt);
    }

    private static Task<IChannel> CreatePublishChannelAsync(IConnection connection, CancellationToken ct) =>
        connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);

    /// <summary>
    /// Returns the publishing channel, opened again if a channel-level error closed it, so that one failed publish does
    /// not make every later delivery fail to settle. Deliveries are dispatched one at a time, so no lock is needed.
    /// </summary>
    private async Task<IChannel> GetPublishChannelAsync(CancellationToken ct)
    {
        if (_publishChannel is { IsOpen: true })
        {
            return _publishChannel;
        }

        if (_publishChannel is not null)
        {
            await _publishChannel.DisposeAsync();
        }

        _publishChannel = await CreatePublishChannelAsync(_connection!, ct);
        return _publishChannel;
    }

    private async Task TryRequeueAsync(ulong deliveryTag)
    {
        try
        {
            if (_channel is { IsOpen: true })
            {
                await _channel.BasicNackAsync(deliveryTag, false, true);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The channel is gone; the broker requeues every unacknowledged delivery when it closes.
            LogRequeueFailed(_logger, ex, _queueName);
        }
    }

    private async Task ProcessMessageAsync(string routingKey, ReadOnlyMemory<byte> body, string correlationId, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetString(body.Span);

        using var scope = _serviceProvider.CreateScope();
        var correlationAccessor = scope.ServiceProvider.GetRequiredService<CorrelationIdAccessor>();
        correlationAccessor.Set(correlationId);

        if (!_eventTypeMap.TryGetValue(routingKey, out var eventType))
        {
            LogNoHandlerForRoutingKey(_logger, routingKey);
            return;
        }

        var @event = JsonSerializer.Deserialize(json, eventType, JsonDefaults.Options);
        if (@event == null)
        {
            LogDeserializationFailed(_logger, routingKey);
            return;
        }

        var handlerType = typeof(IEventHandler<>).MakeGenericType(eventType);
        var handler = scope.ServiceProvider.GetService(handlerType);
        if (handler == null)
        {
            LogNoHandlerForEventType(_logger, eventType.Name);
            return;
        }

        // DoNotWrapExceptions: a handler's own exception, not TargetInvocationException, reaches the error handling
        // and the span's error.type.
        var method = handlerType.GetMethod("HandleAsync")!;
        await (Task)method.Invoke(handler, BindingFlags.DoNotWrapExceptions, binder: null, [@event, ct], culture: null)!;

        LogProcessed(_logger, routingKey, correlationId);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_channel != null) await _channel.CloseAsync(cancellationToken);
        if (_publishChannel != null) await _publishChannel.CloseAsync(cancellationToken);
        if (_connection != null) await _connection.CloseAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }

    // The failure, retry and dead-letter lines carry the event type, the message id, the queue and the attempt only:
    // never the payload (PHI). The exception and its stack trace are logged with the failed attempt.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Handling {EventType} message {MessageId} from queue {Queue} failed on attempt {Attempt} of {MaxAttempts}")]
    private static partial void LogAttemptFailed(ILogger logger, Exception exception, string eventType, string messageId, string queue, int attempt, int maxAttempts);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retrying {EventType} message {MessageId} from queue {Queue}: attempt {Attempt} of {MaxAttempts} in {RetryDelay}")]
    private static partial void LogRetryScheduled(ILogger logger, string eventType, string messageId, string queue, int attempt, int maxAttempts, TimeSpan retryDelay);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dead-lettered {EventType} message {MessageId} from queue {Queue} after {Attempts} attempts")]
    private static partial void LogDeadLettered(ILogger logger, string eventType, string messageId, string queue, int attempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not settle {EventType} message {MessageId} from queue {Queue}; requeueing it")]
    private static partial void LogSettlementFailed(ILogger logger, Exception exception, string eventType, string messageId, string queue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not requeue a message from queue {Queue}; the broker requeues it when the channel closes")]
    private static partial void LogRequeueFailed(ILogger logger, Exception exception, string queue);

    [LoggerMessage(Level = LogLevel.Information, Message = "Event consumer started. Queue: {Queue}, RoutingKeys: {RoutingKeys}")]
    private static partial void LogConsumerStarted(ILogger logger, string queue, string[] routingKeys);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No handler registered for routing key {RoutingKey}")]
    private static partial void LogNoHandlerForRoutingKey(ILogger logger, string routingKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to deserialize event for routing key {RoutingKey}")]
    private static partial void LogDeserializationFailed(ILogger logger, string routingKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No IEventHandler<{EventType}> registered")]
    private static partial void LogNoHandlerForEventType(ILogger logger, string eventType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Processed event {EventType} with CorrelationId: {CorrelationId}")]
    private static partial void LogProcessed(ILogger logger, string eventType, string correlationId);
}

public class EventConsumerOptions
{
    public string QueueName { get; set; } = string.Empty;
    public string[] RoutingKeys { get; set; } = [];
    public Dictionary<string, Type> EventTypeMap { get; set; } = new();

    /// <summary>
    /// Gets or sets the number of attempts a message gets, the first delivery included, before it is moved to the
    /// dead-letter queue. The default is 3, the v2 policy (ADR-016).
    /// </summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>
    /// Gets or sets how long a failed message waits in the retry queue before its next attempt. The default is one
    /// second. Other messages on the queue are handled meanwhile.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);
}
