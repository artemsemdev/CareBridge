namespace CareBridge.BuildingBlocks.Observability.Tracing;

/// <summary>
/// Attribute names and values from the OpenTelemetry semantic conventions for messaging spans
/// (https://opentelemetry.io/docs/specs/semconv/messaging/), for transports that CareBridge instruments itself.
/// Never put message payloads or anything derived from them in span attributes: identifiers of the message, the
/// destination and the operation only (docs/developer/observability.md, "PHI rules").
/// </summary>
public static class MessagingAttributes
{
    /// <summary><c>messaging.system</c>, for example <see cref="Systems.RabbitMq"/>.</summary>
    public const string System = "messaging.system";

    /// <summary><c>messaging.operation.type</c>, one of <see cref="OperationTypes"/>.</summary>
    public const string OperationType = "messaging.operation.type";

    /// <summary><c>messaging.operation.name</c>, the system-specific operation, for example <c>publish</c>.</summary>
    public const string OperationName = "messaging.operation.name";

    /// <summary><c>messaging.destination.name</c>; for RabbitMQ <c>{exchange}:{routing key}</c>, plus <c>:{queue}</c> when consuming.</summary>
    public const string DestinationName = "messaging.destination.name";

    /// <summary><c>messaging.consumer.group.name</c>; for RabbitMQ the queue a consumer reads.</summary>
    public const string ConsumerGroupName = "messaging.consumer.group.name";

    /// <summary><c>messaging.message.id</c>: the message (event) id.</summary>
    public const string MessageId = "messaging.message.id";

    /// <summary><c>messaging.message.conversation_id</c>: the correlation id.</summary>
    public const string ConversationId = "messaging.message.conversation_id";

    /// <summary><c>messaging.message.body.size</c>, in bytes.</summary>
    public const string BodySize = "messaging.message.body.size";

    /// <summary><c>messaging.rabbitmq.destination.routing_key</c>.</summary>
    public const string RabbitMqRoutingKey = "messaging.rabbitmq.destination.routing_key";

    /// <summary><c>messaging.rabbitmq.message.delivery_tag</c>.</summary>
    public const string RabbitMqDeliveryTag = "messaging.rabbitmq.message.delivery_tag";

    /// <summary><c>server.address</c>: the broker host.</summary>
    public const string ServerAddress = "server.address";

    /// <summary><c>server.port</c>: the broker port.</summary>
    public const string ServerPort = "server.port";

    /// <summary><c>error.type</c>: the exception type name when the operation failed. Never the exception message.</summary>
    public const string ErrorType = "error.type";

    /// <summary>Values of <see cref="System"/>.</summary>
    public static class Systems
    {
        /// <summary>RabbitMQ.</summary>
        public const string RabbitMq = "rabbitmq";
    }

    /// <summary>Values of <see cref="OperationType"/>.</summary>
    public static class OperationTypes
    {
        /// <summary>A message is sent to a destination (a producer span).</summary>
        public const string Send = "send";

        /// <summary>A received message is processed (a consumer span).</summary>
        public const string Process = "process";
    }
}
