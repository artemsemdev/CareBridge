using System.Text;
using System.Text.Json;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace CareBridge.Shared.Infrastructure.Eventing;

// Security: RabbitMQ credentials loaded from configuration (env var or Key Vault in production).
// In production, TLS is required for AMQP connections. See security-and-compliance.md §Encryption.
// Audit: All published events are consumed by the Audit Service for immutable audit trail.
// Tracing: every publish is a producer span whose W3C trace context travels in the message headers (#42).
public partial class RabbitMqEventPublisher : IEventPublisher, IAsyncDisposable
{
    private const string ExchangeName = EventBusTopology.ExchangeName;

    private readonly ICorrelationIdAccessor _correlationAccessor;
    private readonly ILogger<RabbitMqEventPublisher> _logger;
    private readonly BrokerEndpoint _broker;
    private readonly IConnection _connection;
    private readonly IChannel _channel;

    public RabbitMqEventPublisher(
        ICorrelationIdAccessor correlationAccessor,
        IConfiguration configuration,
        ILogger<RabbitMqEventPublisher> logger)
    {
        _correlationAccessor = correlationAccessor;
        _logger = logger;

        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMQ:Host"] ?? "localhost",
            Port = int.Parse(configuration["RabbitMQ:Port"] ?? "5672"),
            UserName = configuration["RabbitMQ:User"] ?? "guest",
            Password = configuration["RabbitMQ:Password"] ?? "guest"
        };
        _broker = new BrokerEndpoint(factory.HostName, factory.Port);

        _connection = factory.CreateConnectionAsync().GetAwaiter().GetResult();
        _channel = _connection.CreateChannelAsync().GetAwaiter().GetResult();
        _channel.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true).GetAwaiter().GetResult();
    }

    public async Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : IntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(@event);

        var routingKey = typeof(T).Name;
        var json = JsonSerializer.Serialize(@event, JsonDefaults.Options);
        var body = Encoding.UTF8.GetBytes(json);
        var correlationId = _correlationAccessor.CorrelationId;
        var messageId = @event.EventId.ToString();

        var headers = new Dictionary<string, object?>
        {
            ["event-type"] = typeof(T).FullName,
            ["correlation-id"] = correlationId
        };

        using var activity = RabbitMqTelemetry.StartPublish(ExchangeName, routingKey, messageId, correlationId, body.Length, _broker, headers);

        var properties = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            CorrelationId = correlationId,
            MessageId = messageId,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Headers = headers
        };

        try
        {
            await _channel.BasicPublishAsync(ExchangeName, routingKey, false, properties, body, ct);
        }
        catch (Exception ex)
        {
            RabbitMqTelemetry.RecordFailure(activity, ex);
            throw;
        }

        LogPublished(_logger, routingKey, @event.EventId, correlationId);
    }

    public async ValueTask DisposeAsync()
    {
        await _channel.CloseAsync();
        await _connection.CloseAsync();
        GC.SuppressFinalize(this);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Published event {EventType} with Id {EventId}, CorrelationId: {CorrelationId}")]
    private static partial void LogPublished(ILogger logger, string eventType, Guid eventId, string correlationId);
}
