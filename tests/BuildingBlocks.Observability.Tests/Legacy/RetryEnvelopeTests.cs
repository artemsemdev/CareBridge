using System.Diagnostics.Metrics;
using System.Text;
using CareBridge.BuildingBlocks.Observability.Metrics;
using CareBridge.Shared.Infrastructure.Eventing;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The headers and copies of the legacy consumer's retry and dead-letter path (#168), without a broker. The broker
/// round trip is covered by <see cref="RabbitMqDeadLetterTests"/>.
/// </summary>
public sealed class RetryEnvelopeTests
{
    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public void Topology_NamesTheRetryAndDeadLetterQueuesAfterTheQueue()
    {
        EventBusTopology.RetryQueueName("audit-service").ShouldBe("audit-service.retry");
        EventBusTopology.DeadLetterQueueName("audit-service").ShouldBe("audit-service.dlq");
        EventBusTopology.DeadLetterExchangeName.ShouldBe("carebridge.events.dlx");
    }

    [Theory]
    [MemberData(nameof(RetryCounts))]
    public void GetAttempt_IsTheRetryCountPlusOne(object? retryCount, int expectedAttempt)
    {
        var headers = new Dictionary<string, object?> { [RetryEnvelope.RetryCountHeader] = retryCount };

        RetryEnvelope.GetAttempt(headers).ShouldBe(expectedAttempt);
    }

    public static TheoryData<object?, int> RetryCounts() => new()
    {
        { 0, 1 },
        { 1, 2 },
        { 2L, 3 },
        { (byte)4, 5 },
        { Encoding.UTF8.GetBytes("2"), 3 },
        { "1", 2 },
        { -3, 1 },
        { "not a number", 1 },
        { null, 1 },
    };

    [Fact]
    public void GetAttempt_WithoutHeaders_IsTheFirstAttempt()
    {
        RetryEnvelope.GetAttempt(null).ShouldBe(1);
        RetryEnvelope.GetAttempt(new Dictionary<string, object?>()).ShouldBe(1);
    }

    [Fact]
    public void GetOriginalDestination_OfAFirstDelivery_IsTheDelivery()
    {
        var headers = new Dictionary<string, object?> { ["traceparent"] = Encoding.UTF8.GetBytes(TraceParent) };

        RetryEnvelope.GetOriginalDestination("carebridge.events", "CaseCreated", headers)
            .ShouldBe(("carebridge.events", "CaseCreated"));
    }

    [Fact]
    public void GetOriginalDestination_OfARetry_ComesFromTheHeaders()
    {
        // A retry arrives from the retry queue through the default exchange, routed by the queue name.
        var headers = new Dictionary<string, object?>
        {
            [RetryEnvelope.OriginalExchangeHeader] = Encoding.UTF8.GetBytes("carebridge.events"),
            [RetryEnvelope.OriginalRoutingKeyHeader] = Encoding.UTF8.GetBytes("CaseCreated"),
        };

        RetryEnvelope.GetOriginalDestination(string.Empty, "audit-service", headers)
            .ShouldBe(("carebridge.events", "CaseCreated"));
    }

    [Fact]
    public void ForRetry_KeepsTheMessageAndItsTraceContext_AndCountsTheRetry()
    {
        var delivery = Delivery();

        var retry = RetryEnvelope.ForRetry(delivery, "carebridge.events", "CaseCreated", failedAttempt: 1, TimeSpan.FromMilliseconds(1500));

        retry.MessageId.ShouldBe(delivery.MessageId);
        retry.CorrelationId.ShouldBe(delivery.CorrelationId);
        retry.ContentType.ShouldBe("application/json");
        retry.DeliveryMode.ShouldBe(DeliveryModes.Persistent);
        retry.Timestamp.ShouldBe(delivery.Timestamp);
        retry.Expiration.ShouldBe("1500");

        var headers = retry.Headers.ShouldNotBeNull();
        headers["traceparent"].ShouldBe(delivery.Headers!["traceparent"]);
        headers["event-type"].ShouldBe(delivery.Headers["event-type"]);
        headers[RetryEnvelope.RetryCountHeader].ShouldBe(1);
        headers[RetryEnvelope.OriginalExchangeHeader].ShouldBe("carebridge.events");
        headers[RetryEnvelope.OriginalRoutingKeyHeader].ShouldBe("CaseCreated");

        // The next delivery of the copy is the second attempt.
        RetryEnvelope.GetAttempt(headers).ShouldBe(2);
    }

    [Fact]
    public void ForRetry_DropsTheBrokersDeadLetterHistory()
    {
        var delivery = Delivery(new Dictionary<string, object?>
        {
            ["x-death"] = new List<object?> { new Dictionary<string, object?> { ["count"] = 1L } },
            ["x-first-death-queue"] = Encoding.UTF8.GetBytes("audit-service.retry"),
            ["x-last-death-reason"] = Encoding.UTF8.GetBytes("expired"),
            [RetryEnvelope.RetryCountHeader] = 1,
        });

        var retry = RetryEnvelope.ForRetry(delivery, "carebridge.events", "CaseCreated", failedAttempt: 2, TimeSpan.Zero);

        var headers = retry.Headers.ShouldNotBeNull();
        headers.Keys.ShouldNotContain(key => key.StartsWith("x-death", StringComparison.Ordinal)
            || key.StartsWith("x-first-death-", StringComparison.Ordinal)
            || key.StartsWith("x-last-death-", StringComparison.Ordinal));
        headers[RetryEnvelope.RetryCountHeader].ShouldBe(2);
        retry.Expiration.ShouldBe("0");
    }

    [Fact]
    public void ForDeadLetter_RecordsTheAttemptsAndTheExceptionType_NeverItsMessage()
    {
        var delivery = Delivery();

        var deadLetter = RetryEnvelope.ForDeadLetter(
            delivery, "carebridge.events", "CaseCreated", attempts: 3, new InvalidOperationException("Synthetic Testpatient"));

        deadLetter.MessageId.ShouldBe(delivery.MessageId);
        deadLetter.Expiration.ShouldBeNull();
        var headers = deadLetter.Headers.ShouldNotBeNull();
        headers[RetryEnvelope.AttemptsHeader].ShouldBe(3);
        headers[RetryEnvelope.ExceptionTypeHeader].ShouldBe(typeof(InvalidOperationException).FullName);
        headers["traceparent"].ShouldBe(delivery.Headers!["traceparent"]);
        headers.Values.ShouldAllBe(value => !(value is string && ((string)value!).Contains("Synthetic Testpatient")));
    }

    [Fact]
    public void Consumer_RejectsOptionsWithoutAnAttempt()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new MessagingMetrics(services.GetRequiredService<IMeterFactory>());
        var configuration = new ConfigurationBuilder().Build();

        Should.Throw<ArgumentOutOfRangeException>(() => new EventConsumerBackgroundService(
            services, configuration, NullLogger<EventConsumerBackgroundService>.Instance, metrics,
            new EventConsumerOptions { QueueName = "audit-service", MaxAttempts = 0 }));
        Should.Throw<ArgumentOutOfRangeException>(() => new EventConsumerBackgroundService(
            services, configuration, NullLogger<EventConsumerBackgroundService>.Instance, metrics,
            new EventConsumerOptions { QueueName = "audit-service", RetryDelay = TimeSpan.FromSeconds(-1) }));
    }

    [Fact]
    public void ConsumerOptions_DefaultToThreeAttempts()
    {
        new EventConsumerOptions().MaxAttempts.ShouldBe(3);
    }

    [Fact]
    public void DeadLetteredCounter_FollowsTheMetricConventions_AndCountsOneMessage()
    {
        using var services = new ServiceCollection().AddMetrics().AddSingleton<MessagingMetrics>().BuildServiceProvider();
        var meterFactory = services.GetRequiredService<IMeterFactory>();
        var measurements = new List<(string Meter, string Instrument, string? Unit, long Value, int Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (ReferenceEquals(instrument.Meter.Scope, meterFactory))
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Add((instrument.Meter.Name, instrument.Name, instrument.Unit, value, tags.Length)));
        listener.Start();

        services.GetRequiredService<MessagingMetrics>().MessageDeadLettered();

        measurements.ShouldHaveSingleItem().ShouldBe(("CareBridge.Messaging", "carebridge.messaging.dead_lettered", "{message}", 1L, 0));
        MetricConventions.IsValidMeterName(MessagingMetrics.MeterName).ShouldBeTrue();
        MetricConventions.IsValidInstrumentName(MessagingMetrics.DeadLettered).ShouldBeTrue();
    }

    private static BasicProperties Delivery(Dictionary<string, object?>? headers = null)
    {
        headers ??= [];
        headers["traceparent"] = Encoding.UTF8.GetBytes(TraceParent);
        headers["event-type"] = Encoding.UTF8.GetBytes("CareBridge.Shared.Contracts.Events.CaseCreated");
        headers["correlation-id"] = Encoding.UTF8.GetBytes("corr-synthetic");

        return new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            CorrelationId = "corr-synthetic",
            MessageId = Guid.NewGuid().ToString(),
            Timestamp = new AmqpTimestamp(1_700_000_000),
            Headers = headers,
        };
    }
}
