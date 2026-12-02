using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using CareBridge.BuildingBlocks.Observability.Tracing;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Eventing;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The legacy consumer's error policy (#168, finding F3): a message whose handler keeps failing is attempted
/// <see cref="EventConsumerOptions.MaxAttempts"/> times through the retry queue, then moved to the dead-letter queue,
/// while the other messages on the queue keep flowing. Runs the real publisher and consumer against RabbitMQ in a
/// container.
/// </summary>
public sealed class RabbitMqDeadLetterTests(RabbitMqFixture broker, ITestOutputHelper output) : IClassFixture<RabbitMqFixture>
{
    // Synthetic only (ADR-010). Used to prove that the payload never reaches the logs.
    private const string SyntheticPatientName = "Synthetic Deadletter";

    private static readonly ActivitySource TestSource = new(LegacyApp.TestSourceName);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task PoisonMessage_IsAttemptedThreeTimes_ThenMovedToTheDeadLetterQueue()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue, options => options.RetryDelay = TimeSpan.FromMilliseconds(200));
        using var deadLettered = new DeadLetterCounter(app.Services.GetRequiredService<IMeterFactory>());

        var poison = NewCaseCreated();
        app.Handler.FailAlways(poison.CaseId, "Synthetic handler failure");
        await app.Publisher.PublishAsync(poison, CancellationToken);

        await WaitForMessagesAsync(EventBusTopology.DeadLetterQueueName(queue), 1);

        // The counter and the log line follow the broker's confirmation of the dead letter.
        await Eventually.UntilAsync(
            _ => Task.FromResult(deadLettered.Count > 0 && app.Logs.Records.Any(record => record.EventName == "LogDeadLettered")),
            Timeout,
            "the dead letter is counted and logged",
            cancellationToken: CancellationToken);

        // Exactly three attempts, and nothing left to retry: the queue and the retry queue are empty.
        var calls = app.Handler.CallsFor(poison.CaseId);
        output.WriteLine($"{calls.Count} attempts, then dead-lettered to {EventBusTopology.DeadLetterQueueName(queue)}");
        calls.Count.ShouldBe(3);
        calls.ShouldAllBe(call => call.Failed);
        (await MessageCountAsync(queue)).ShouldBe(0u);
        (await MessageCountAsync(EventBusTopology.RetryQueueName(queue))).ShouldBe(0u);

        // The dead letter is the original message: same id, same body, with the attempts and the exception type.
        var deadLetter = (await GetAsync(EventBusTopology.DeadLetterQueueName(queue))).ShouldNotBeNull();
        deadLetter.Exchange.ShouldBe(EventBusTopology.DeadLetterExchangeName);
        deadLetter.RoutingKey.ShouldBe(queue);
        deadLetter.BasicProperties.MessageId.ShouldBe(poison.EventId.ToString());
        var headers = deadLetter.BasicProperties.Headers.ShouldNotBeNull();
        headers[RetryEnvelope.AttemptsHeader].ShouldBe(3);
        Text(headers[RetryEnvelope.ExceptionTypeHeader]).ShouldBe(typeof(InvalidOperationException).FullName);
        Text(headers[RetryEnvelope.OriginalExchangeHeader]).ShouldBe(EventBusTopology.ExchangeName);
        Text(headers[RetryEnvelope.OriginalRoutingKeyHeader]).ShouldBe(nameof(CaseCreated));
        headers.Keys.ShouldNotContain(key => key.StartsWith("x-death", StringComparison.Ordinal));
        JsonSerializer.Deserialize<CaseCreated>(deadLetter.Body.Span, JsonDefaults.Options).ShouldNotBeNull().CaseId.ShouldBe(poison.CaseId);

        // One dead-letter log line with the event type, the message id, the queue and the attempt count only.
        var log = app.Logs.Records.Where(record => record.EventName == "LogDeadLettered").ShouldHaveSingleItem();
        log.State.Keys.ShouldBe(["Attempts", "EventType", "MessageId", "Queue", "{OriginalFormat}"], ignoreOrder: true);
        log.State["EventType"].ShouldBe(nameof(CaseCreated));
        log.State["MessageId"].ShouldBe(poison.EventId.ToString());
        log.State["Queue"].ShouldBe(queue);
        log.State["Attempts"].ShouldBe(3);
        log.Exception.ShouldBeNull();
        app.Logs.Records.ShouldAllBe(record => !record.Message.Contains(SyntheticPatientName));

        deadLettered.Count.ShouldBe(1);
    }

    [IntegrationFact]
    public async Task HealthyMessages_AreHandled_WhileAPoisonMessageWaitsForItsRetry()
    {
        var queue = UniqueQueue();

        // A retry delay far longer than the test: the poison message stays in the retry queue throughout.
        await using var app = await LegacyApp.StartAsync(broker, queue, options => options.RetryDelay = TimeSpan.FromMinutes(5));

        var poison = NewCaseCreated();
        app.Handler.FailAlways(poison.CaseId, "Synthetic handler failure");
        await app.Publisher.PublishAsync(poison, CancellationToken);
        await Eventually.UntilAsync(
            _ => Task.FromResult(app.Handler.CallsFor(poison.CaseId).Count == 1),
            Timeout,
            "the poison message's first attempt",
            cancellationToken: CancellationToken);

        var healthy = Enumerable.Range(0, 3).Select(_ => NewCaseCreated()).ToList();
        foreach (var caseCreated in healthy)
        {
            await app.Publisher.PublishAsync(caseCreated, CancellationToken);
        }

        foreach (var caseCreated in healthy)
        {
            await app.Handler.WaitForAsync(caseCreated.CaseId);
        }

        // Deliveries are handled one at a time, so the poison message's retry copy was published before the healthy
        // messages were handled: it waits in the retry queue and blocks nothing.
        app.Handler.CallsFor(poison.CaseId).Count.ShouldBe(1);
        (await MessageCountAsync(EventBusTopology.RetryQueueName(queue))).ShouldBe(1u);
        (await MessageCountAsync(EventBusTopology.DeadLetterQueueName(queue))).ShouldBe(0u);
    }

    [IntegrationFact]
    public async Task EveryAttempt_ContinuesTheProducersTrace_AndTheDeadLetterKeepsTheTraceContext()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue, options => options.RetryDelay = TimeSpan.FromMilliseconds(200));

        var poison = NewCaseCreated();
        app.Handler.FailAlways(poison.CaseId, "Synthetic handler failure");
        ActivityContext request;
        using (var activity = TestSource.StartActivity("POST /api/cases", ActivityKind.Server).ShouldNotBeNull())
        {
            request = activity.Context;
            await app.Publisher.PublishAsync(poison, CancellationToken);
        }

        await WaitForMessagesAsync(EventBusTopology.DeadLetterQueueName(queue), 1);
        var producer = await app.Spans.WaitForAsync(span => span.Kind == ActivityKind.Producer && span.TraceId == request.TraceId);
        var messageId = poison.EventId.ToString();
        var attempts = await Eventually.ReturnsAsync(
            _ => Task.FromResult(app.Spans.Where(span =>
                span.Kind == ActivityKind.Consumer && Equals(span.GetTagItem(MessagingAttributes.MessageId), messageId))),
            spans => spans.Count == 3,
            Timeout,
            "the three consumer spans are exported",
            cancellationToken: CancellationToken);

        // Every attempt is a child of the original producer span, with the original destination in its name.
        foreach (var attempt in attempts)
        {
            output.WriteLine($"{attempt.DisplayName}: trace {attempt.TraceId}, parent {attempt.ParentSpanId}, {attempt.Status}");
            attempt.TraceId.ShouldBe(request.TraceId);
            attempt.ParentSpanId.ShouldBe(producer.SpanId);
            attempt.DisplayName.ShouldBe($"process carebridge.events:CaseCreated:{queue}");
            attempt.Status.ShouldBe(ActivityStatusCode.Error);
        }

        app.Handler.CallsFor(poison.CaseId).ShouldAllBe(call => call.Span.TraceId == request.TraceId);

        // The dead letter still carries the producer's traceparent, so a replay continues the same trace.
        var deadLetter = (await GetAsync(EventBusTopology.DeadLetterQueueName(queue))).ShouldNotBeNull();
        var headers = deadLetter.BasicProperties.Headers.ShouldNotBeNull();
        ActivityContext.TryParse(Text(headers["traceparent"]), null, out var carried).ShouldBeTrue();
        carried.TraceId.ShouldBe(request.TraceId);
        carried.SpanId.ShouldBe(producer.SpanId);
        deadLetter.BasicProperties.MessageId.ShouldBe(messageId);
    }

    private static string UniqueQueue() => $"dead-letter-tests-{Guid.NewGuid():N}";

    private static CaseCreated NewCaseCreated() => new()
    {
        CaseId = Guid.NewGuid(),
        PatientId = "SYN-0002",
        PatientName = SyntheticPatientName,
        DiagnosisCode = "Z00.00",
        DiagnosisDescription = "Synthetic diagnosis description",
        DischargeDate = DateTimeOffset.UtcNow.AddDays(-1),
        Status = CaseStatus.Active,
    };

    private static string? Text(object? header) => header is byte[] bytes ? Encoding.UTF8.GetString(bytes) : header?.ToString();

    private async Task WaitForMessagesAsync(string queue, uint count) =>
        await Eventually.UntilAsync(
            async _ => await MessageCountAsync(queue) >= count,
            Timeout,
            $"{count} message(s) in {queue}",
            pollInterval: TimeSpan.FromMilliseconds(200),
            cancellationToken: CancellationToken);

    private async Task<uint> MessageCountAsync(string queue)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: CancellationToken);
        var declared = await channel.QueueDeclarePassiveAsync(queue, CancellationToken);
        return declared.MessageCount;
    }

    private async Task<BasicGetResult?> GetAsync(string queue)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: CancellationToken);
        return await channel.BasicGetAsync(queue, autoAck: true, CancellationToken);
    }

    private Task<IConnection> ConnectAsync() =>
        new ConnectionFactory { HostName = broker.Host, Port = broker.Port, UserName = broker.UserName, Password = broker.Password }
            .CreateConnectionAsync(CancellationToken);

    /// <summary>Counts <c>carebridge.messaging.dead_lettered</c> on one host's meters.</summary>
    private sealed class DeadLetterCounter : IDisposable
    {
        private readonly MeterListener _listener = new();
        private long _count;

        public DeadLetterCounter(IMeterFactory meterFactory)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Name == MessagingMetrics.DeadLettered && ReferenceEquals(instrument.Meter.Scope, meterFactory))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref _count, value));
            _listener.Start();
        }

        public long Count => Interlocked.Read(ref _count);

        public void Dispose() => _listener.Dispose();
    }
}
