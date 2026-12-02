using System.Globalization;
using System.Text;
using RabbitMQ.Client;

namespace CareBridge.Shared.Infrastructure.Eventing;

/// <summary>
/// The headers that carry a legacy event through its retries and into the dead-letter queue (#168), and the copies the
/// consumer publishes. A copy keeps the body, the message id, the correlation id and every application header, so the
/// W3C trace context (<c>traceparent</c>, <c>tracestate</c>, <c>baggage</c>) of the original publish travels with it.
/// </summary>
public static class RetryEnvelope
{
    /// <summary>How many times the message has been retried: the attempt that receives it is this count plus one.</summary>
    public const string RetryCountHeader = "x-retry-count";

    /// <summary>The exchange the event was first published to, kept because a retry arrives through the default exchange.</summary>
    public const string OriginalExchangeHeader = "x-original-exchange";

    /// <summary>The routing key the event was first published with (the event type name), which selects its handler.</summary>
    public const string OriginalRoutingKeyHeader = "x-original-routing-key";

    /// <summary>On a dead letter: the number of attempts made.</summary>
    public const string AttemptsHeader = "x-attempts";

    /// <summary>On a dead letter: the type of the exception the last attempt failed with. Never the exception message.</summary>
    public const string ExceptionTypeHeader = "x-exception-type";

    // Set by the broker when the retry queue dead-letters an expired message. A copy is a new message, so they are
    // dropped: RabbitMQ 4 ignores x-death set by a client, and the history would only grow with every retry.
    private static readonly string[] BrokerHeaderPrefixes = ["x-death", "x-first-death-", "x-last-death-"];

    /// <summary>Returns the attempt number of a delivery: one for the first delivery, two for the first retry, and so on.</summary>
    /// <param name="headers">The delivery's headers.</param>
    /// <returns>The attempt number, at least one. A missing or unreadable count counts as the first attempt.</returns>
    public static int GetAttempt(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue(RetryCountHeader, out var value))
        {
            return 1;
        }

        long retries = value switch
        {
            int number => number,
            long number => number,
            short number => number,
            byte number => number,
            sbyte number => number,
            uint number => number,
            ushort number => number,
            byte[] text when long.TryParse(Encoding.UTF8.GetString(text), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            string text when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0,
        };

        return retries <= 0 ? 1 : (int)Math.Min(retries + 1, int.MaxValue);
    }

    /// <summary>
    /// Returns where the event was first published. A first delivery comes from there; a retry comes from the retry
    /// queue through the default exchange and names the original in its headers.
    /// </summary>
    /// <param name="exchange">The exchange of the delivery.</param>
    /// <param name="routingKey">The routing key of the delivery.</param>
    /// <param name="headers">The delivery's headers.</param>
    /// <returns>The original exchange and routing key.</returns>
    public static (string Exchange, string RoutingKey) GetOriginalDestination(
        string exchange,
        string routingKey,
        IDictionary<string, object?>? headers) =>
        (GetString(headers, OriginalExchangeHeader) ?? exchange, GetString(headers, OriginalRoutingKeyHeader) ?? routingKey);

    /// <summary>Creates the properties of the copy that waits in the retry queue before attempt <paramref name="failedAttempt"/> + 1.</summary>
    /// <param name="delivery">The properties of the delivery that failed.</param>
    /// <param name="originalExchange">The exchange the event was first published to.</param>
    /// <param name="originalRoutingKey">The routing key the event was first published with.</param>
    /// <param name="failedAttempt">The attempt that failed.</param>
    /// <param name="delay">How long the copy waits in the retry queue (the per-message TTL).</param>
    /// <returns>The properties for the copy.</returns>
    public static BasicProperties ForRetry(
        IReadOnlyBasicProperties delivery,
        string originalExchange,
        string originalRoutingKey,
        int failedAttempt,
        TimeSpan delay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempt, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);

        var properties = Copy(delivery, originalExchange, originalRoutingKey);
        properties.Headers![RetryCountHeader] = failedAttempt;
        properties.Expiration = ((long)delay.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        return properties;
    }

    /// <summary>Creates the properties of the copy that goes to the dead-letter queue after the last attempt.</summary>
    /// <param name="delivery">The properties of the delivery that failed.</param>
    /// <param name="originalExchange">The exchange the event was first published to.</param>
    /// <param name="originalRoutingKey">The routing key the event was first published with.</param>
    /// <param name="attempts">The number of attempts made.</param>
    /// <param name="exception">The exception the last attempt failed with. Only its type is recorded.</param>
    /// <returns>The properties for the dead letter.</returns>
    public static BasicProperties ForDeadLetter(
        IReadOnlyBasicProperties delivery,
        string originalExchange,
        string originalRoutingKey,
        int attempts,
        Exception exception)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        ArgumentNullException.ThrowIfNull(exception);

        var properties = Copy(delivery, originalExchange, originalRoutingKey);
        properties.Headers![AttemptsHeader] = attempts;
        properties.Headers[ExceptionTypeHeader] = exception.GetType().FullName ?? exception.GetType().Name;
        return properties;
    }

    private static BasicProperties Copy(IReadOnlyBasicProperties delivery, string originalExchange, string originalRoutingKey)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        var headers = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (delivery.Headers is not null)
        {
            foreach (var (key, value) in delivery.Headers)
            {
                if (!BrokerHeaderPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    headers[key] = value;
                }
            }
        }

        headers[OriginalExchangeHeader] = originalExchange;
        headers[OriginalRoutingKeyHeader] = originalRoutingKey;

        // Expiration (the retry delay) and UserId (checked by the broker against the connection) are not copied.
        var properties = new BasicProperties
        {
            AppId = delivery.AppId,
            ContentEncoding = delivery.ContentEncoding,
            ContentType = delivery.ContentType,
            CorrelationId = delivery.CorrelationId,
            DeliveryMode = DeliveryModes.Persistent,
            Headers = headers,
            MessageId = delivery.MessageId,
            Type = delivery.Type,
        };

        if (delivery.IsPriorityPresent())
        {
            properties.Priority = delivery.Priority;
        }

        if (delivery.IsTimestampPresent())
        {
            properties.Timestamp = delivery.Timestamp;
        }

        return properties;
    }

    private static string? GetString(IDictionary<string, object?>? headers, string key) =>
        headers is not null && headers.TryGetValue(key, out var value)
            ? value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string text => text,
                _ => null,
            }
            : null;
}
