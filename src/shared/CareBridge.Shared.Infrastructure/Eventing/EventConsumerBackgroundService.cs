using System.Reflection;
using System.Text;
using System.Text.Json;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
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
public partial class EventConsumerBackgroundService : BackgroundService
{
    private const string ExchangeName = "carebridge.events";

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<EventConsumerBackgroundService> _logger;
    private readonly string _queueName;
    private readonly string[] _routingKeys;
    private readonly Dictionary<string, Type> _eventTypeMap;
    private readonly int _maxRetries;
    private IConnection? _connection;
    private IChannel? _channel;

    public EventConsumerBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<EventConsumerBackgroundService> logger,
        EventConsumerOptions options)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _queueName = options.QueueName;
        _routingKeys = options.RoutingKeys;
        _eventTypeMap = options.EventTypeMap;
        _maxRetries = options.MaxRetries;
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

        await _channel.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
        await _channel.QueueDeclareAsync(_queueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);

        foreach (var routingKey in _routingKeys)
        {
            await _channel.QueueBindAsync(_queueName, ExchangeName, routingKey, cancellationToken: stoppingToken);
        }

        await _channel.BasicQosAsync(0, 10, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            var correlationId = ea.BasicProperties.CorrelationId ?? string.Empty;

            // The span covers handling and the acknowledgement; it continues the publisher's trace.
            using var activity = RabbitMqTelemetry.StartProcess(
                ea.Exchange, ea.RoutingKey, _queueName, ea.BasicProperties.MessageId, correlationId,
                ea.DeliveryTag, ea.Body.Length, broker, ea.BasicProperties.Headers);
            using var logScope = _logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

            try
            {
                await ProcessMessageAsync(ea, correlationId, stoppingToken);
                await _channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (Exception ex)
            {
                RabbitMqTelemetry.RecordFailure(activity, ex);
                LogProcessingFailed(_logger, ex, _queueName);
                var retryCount = GetRetryCount(ea.BasicProperties);
                if (retryCount < _maxRetries)
                {
                    await _channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
                }
                else
                {
                    LogRetriesExceeded(_logger, _maxRetries, ea.DeliveryTag);
                    await _channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                }
            }
        };

        await _channel.BasicConsumeAsync(_queueName, false, consumer, stoppingToken);

        LogConsumerStarted(_logger, _queueName, _routingKeys);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task ProcessMessageAsync(BasicDeliverEventArgs ea, string correlationId, CancellationToken ct)
    {
        var routingKey = ea.RoutingKey;
        var body = Encoding.UTF8.GetString(ea.Body.ToArray());

        using var scope = _serviceProvider.CreateScope();
        var correlationAccessor = scope.ServiceProvider.GetRequiredService<CorrelationIdAccessor>();
        correlationAccessor.Set(correlationId);

        if (!_eventTypeMap.TryGetValue(routingKey, out var eventType))
        {
            LogNoHandlerForRoutingKey(_logger, routingKey);
            return;
        }

        var @event = JsonSerializer.Deserialize(body, eventType, JsonDefaults.Options);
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

    private static int GetRetryCount(IReadOnlyBasicProperties properties)
    {
        if (properties.Headers != null && properties.Headers.TryGetValue("x-retry-count", out var value))
        {
            return Convert.ToInt32(value);
        }
        return 0;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_channel != null) await _channel.CloseAsync(cancellationToken);
        if (_connection != null) await _connection.CloseAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Error processing message from queue {Queue}")]
    private static partial void LogProcessingFailed(ILogger logger, Exception exception, string queue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message exceeded max retries ({MaxRetries}), discarding. DeliveryTag: {DeliveryTag}")]
    private static partial void LogRetriesExceeded(ILogger logger, int maxRetries, ulong deliveryTag);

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
    public int MaxRetries { get; set; } = 3;
}
