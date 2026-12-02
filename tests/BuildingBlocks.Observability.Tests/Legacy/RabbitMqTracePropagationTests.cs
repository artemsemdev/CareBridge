using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CareBridge.BuildingBlocks.Observability.Tracing;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
using CareBridge.Shared.Infrastructure.Eventing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The legacy RabbitMQ hop (finding F8): the consumer span is a child of the producer span, so one trace runs from the
/// request that published an event into the handler. Spans are exported through the real ServiceDefaults OpenTelemetry
/// pipeline to an in-memory exporter, which also proves that ServiceDefaults registers the <c>CareBridge.*</c> sources.
/// </summary>
public sealed class RabbitMqTracePropagationTests(RabbitMqFixture broker, ITestOutputHelper output) : IClassFixture<RabbitMqFixture>
{
    private const string TestSourceName = "BuildingBlocks.Observability.Tests";
    private const string Exchange = "carebridge.events";

    // Synthetic only (ADR-010). Used to prove that payload values never reach span attributes.
    private const string SyntheticPatientName = "Synthetic Testpatient";
    private const string SyntheticDiagnosis = "Synthetic diagnosis description";

    private static readonly ActivitySource TestSource = new(TestSourceName);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ConsumerSpan_IsAChildOfTheProducerSpan()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue);

        var caseCreated = NewCaseCreated();
        ActivityContext request;
        using (var activity = TestSource.StartActivity("POST /api/cases", ActivityKind.Server).ShouldNotBeNull())
        {
            request = activity.Context;
            await app.Publisher.PublishAsync(caseCreated, CancellationToken);
        }

        var handled = await app.Handler.WaitForAsync(caseCreated.CaseId);
        var consumer = await app.Spans.WaitForAsync(span => span.Kind == ActivityKind.Consumer && span.SpanId == handled.SpanId);
        var producer = app.Spans.Single(span => span.Kind == ActivityKind.Producer && span.TraceId == request.TraceId);

        output.WriteLine($"trace {request.TraceId}: {producer.DisplayName} ({producer.SpanId}) -> {consumer.DisplayName} ({consumer.SpanId})");

        // The producer continues the request; the consumer continues the producer.
        producer.ParentSpanId.ShouldBe(request.SpanId);
        consumer.TraceId.ShouldBe(request.TraceId);
        consumer.ParentSpanId.ShouldBe(producer.SpanId);
        consumer.HasRemoteParent.ShouldBeTrue();

        // The handler runs inside the consumer span.
        handled.TraceId.ShouldBe(request.TraceId);

        producer.Source.Name.ShouldBe(RabbitMqTelemetry.ActivitySourceName);
        consumer.Source.Name.ShouldBe(RabbitMqTelemetry.ActivitySourceName);
    }

    [IntegrationFact]
    public async Task Spans_FollowTheMessagingConventions_AndCarryNoPayload()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue);

        var caseCreated = NewCaseCreated();
        app.UseCorrelationId();
        using (TestSource.StartActivity("POST /api/cases", ActivityKind.Server))
        {
            await app.Publisher.PublishAsync(caseCreated, CancellationToken);
        }

        var handled = await app.Handler.WaitForAsync(caseCreated.CaseId);
        var consumer = await app.Spans.WaitForAsync(span => span.SpanId == handled.SpanId);
        var producer = app.Spans.Single(span => span.SpanId == consumer.ParentSpanId);

        producer.DisplayName.ShouldBe("publish carebridge.events:CaseCreated");
        producer.Kind.ShouldBe(ActivityKind.Producer);
        producer.GetTagItem(MessagingAttributes.System).ShouldBe("rabbitmq");
        producer.GetTagItem(MessagingAttributes.OperationType).ShouldBe("send");
        producer.GetTagItem(MessagingAttributes.OperationName).ShouldBe("publish");
        producer.GetTagItem(MessagingAttributes.DestinationName).ShouldBe("carebridge.events:CaseCreated");
        producer.GetTagItem(MessagingAttributes.RabbitMqRoutingKey).ShouldBe("CaseCreated");
        producer.GetTagItem(MessagingAttributes.MessageId).ShouldBe(caseCreated.EventId.ToString());
        producer.GetTagItem(MessagingAttributes.ConversationId).ShouldBe(app.CorrelationId);
        producer.GetTagItem(MessagingAttributes.ServerAddress).ShouldBe(broker.Host);
        producer.GetTagItem(MessagingAttributes.ServerPort).ShouldBe(broker.Port);

        consumer.DisplayName.ShouldBe($"process carebridge.events:CaseCreated:{queue}");
        consumer.Kind.ShouldBe(ActivityKind.Consumer);
        consumer.GetTagItem(MessagingAttributes.System).ShouldBe("rabbitmq");
        consumer.GetTagItem(MessagingAttributes.OperationType).ShouldBe("process");
        consumer.GetTagItem(MessagingAttributes.ConsumerGroupName).ShouldBe(queue);
        consumer.GetTagItem(MessagingAttributes.MessageId).ShouldBe(caseCreated.EventId.ToString());
        consumer.Status.ShouldBe(ActivityStatusCode.Unset);

        // PHI: the payload carries a (synthetic) patient name and diagnosis; no span attribute may contain them.
        foreach (var span in new[] { producer, consumer })
        {
            foreach (var (key, value) in span.TagObjects)
            {
                var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                text.ShouldNotContain(SyntheticPatientName, customMessage: key);
                text.ShouldNotContain(SyntheticDiagnosis, customMessage: key);
            }
        }
    }

    [IntegrationFact]
    public async Task FailedDelivery_MarksTheConsumerSpanWithTheErrorType_NotTheMessage()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue);
        var caseCreated = NewCaseCreated();
        app.Handler.FailOnce(caseCreated.CaseId, $"Handler failed for {SyntheticPatientName}");

        using (TestSource.StartActivity("POST /api/cases", ActivityKind.Server))
        {
            await app.Publisher.PublishAsync(caseCreated, CancellationToken);
        }

        // The first delivery fails and is requeued; the redelivery succeeds. Both continue the producer's trace.
        var handled = await app.Handler.WaitForAsync(caseCreated.CaseId);
        await app.Spans.WaitForAsync(span => span.SpanId == handled.SpanId);
        var failed = await app.Spans.WaitForAsync(span => span.Kind == ActivityKind.Consumer && span.Status == ActivityStatusCode.Error);

        failed.TraceId.ShouldBe(handled.TraceId);
        failed.GetTagItem(MessagingAttributes.ErrorType).ShouldBe(typeof(InvalidOperationException).FullName);
        failed.StatusDescription.ShouldBe(typeof(InvalidOperationException).FullName);
        failed.TagObjects.ShouldAllBe(tag => !(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).Contains(SyntheticPatientName));
        failed.Events.ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task MessageWithoutTraceContext_StartsANewTrace()
    {
        var queue = UniqueQueue();
        await using var app = await LegacyApp.StartAsync(broker, queue);
        var caseCreated = NewCaseCreated();

        // A message from a publisher that does not propagate trace context, such as a v0.6 service before #42.
        await PublishRawAsync(caseCreated);

        var handled = await app.Handler.WaitForAsync(caseCreated.CaseId);
        var consumer = await app.Spans.WaitForAsync(span => span.SpanId == handled.SpanId);

        consumer.Kind.ShouldBe(ActivityKind.Consumer);
        consumer.ParentSpanId.ShouldBe(default);
    }

    private static string UniqueQueue() => $"observability-tests-{Guid.NewGuid():N}";

    private static CaseCreated NewCaseCreated() => new()
    {
        CaseId = Guid.NewGuid(),
        PatientId = "SYN-0001",
        PatientName = SyntheticPatientName,
        DiagnosisCode = "Z00.00",
        DiagnosisDescription = SyntheticDiagnosis,
        DischargeDate = DateTimeOffset.UtcNow.AddDays(-1),
        Status = CaseStatus.Active,
    };

    private async Task PublishRawAsync(CaseCreated caseCreated)
    {
        var factory = new ConnectionFactory { HostName = broker.Host, Port = broker.Port, UserName = broker.UserName, Password = broker.Password };
        await using var connection = await factory.CreateConnectionAsync(CancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: CancellationToken);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(caseCreated, JsonDefaults.Options));
        var properties = new BasicProperties { ContentType = "application/json", MessageId = caseCreated.EventId.ToString() };
        await channel.BasicPublishAsync(Exchange, nameof(CaseCreated), false, properties, body, CancellationToken);
    }

    /// <summary>
    /// A legacy service in miniature: the real <see cref="RabbitMqEventPublisher"/> and
    /// <see cref="EventConsumerBackgroundService"/> with ServiceDefaults' OpenTelemetry, as <c>AddCareBridgeDefaults</c>
    /// wires them, and a handler that records the span it ran in.
    /// </summary>
    private sealed class LegacyApp : IAsyncDisposable
    {
        private readonly IHost _host;

        private LegacyApp(IHost host, SpanCollection spans)
        {
            _host = host;
            Spans = spans;
        }

        public SpanCollection Spans { get; }

        public string CorrelationId { get; } = $"corr-{Guid.NewGuid():N}";

        public IEventPublisher Publisher => _host.Services.GetRequiredService<IEventPublisher>();

        public RecordingHandler Handler => _host.Services.GetRequiredService<RecordingHandler>();

        public static async Task<LegacyApp> StartAsync(RabbitMqFixture broker, string queue)
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, ApplicationName = "legacy-test-service" });
            builder.Configuration.AddInMemoryCollection(broker.Settings);

            var spans = new SpanCollection();
            builder.ConfigureOpenTelemetry();
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing
                .AddSource(TestSourceName)
                .AddInMemoryExporter(spans));

            builder.Services.AddSingleton<CorrelationIdAccessor>();
            builder.Services.AddSingleton<ICorrelationIdAccessor>(sp => sp.GetRequiredService<CorrelationIdAccessor>());
            builder.Services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
            builder.Services.AddSingleton<RecordingHandler>();
            builder.Services.AddScoped<IEventHandler<CaseCreated>>(sp => sp.GetRequiredService<RecordingHandler>());
            builder.Services.AddSingleton(new EventConsumerOptions
            {
                QueueName = queue,
                RoutingKeys = [nameof(CaseCreated)],
                EventTypeMap = new Dictionary<string, Type> { [nameof(CaseCreated)] = typeof(CaseCreated) },
            });
            builder.Services.AddHostedService<EventConsumerBackgroundService>();

            // Declare and bind the queue up front, so a message published before the consumer is ready is kept.
            await DeclareQueueAsync(broker, queue);

            var host = builder.Build();
            await host.StartAsync(CancellationToken);

            return new LegacyApp(host, spans);
        }

        /// <summary>Sets the correlation id for the calling flow, as the legacy CorrelationIdMiddleware does per request.</summary>
        public void UseCorrelationId() => _host.Services.GetRequiredService<CorrelationIdAccessor>().Set(CorrelationId);

        public async ValueTask DisposeAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await _host.StopAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // Stopping took too long; disposing still releases the host.
            }

            // The publisher is IAsyncDisposable only, so the container must be disposed asynchronously.
            if (_host is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync();
            }
            else
            {
                _host.Dispose();
            }
        }

        private static async Task DeclareQueueAsync(RabbitMqFixture broker, string queue)
        {
            var factory = new ConnectionFactory { HostName = broker.Host, Port = broker.Port, UserName = broker.UserName, Password = broker.Password };
            await using var connection = await factory.CreateConnectionAsync(CancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: CancellationToken);
            await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: CancellationToken);
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: CancellationToken);
            await channel.QueueBindAsync(queue, Exchange, nameof(CaseCreated), cancellationToken: CancellationToken);
        }
    }

    /// <summary>Handles <see cref="CaseCreated"/> and records the span it ran in.</summary>
    private sealed class RecordingHandler : IEventHandler<CaseCreated>
    {
        private readonly Dictionary<Guid, TaskCompletionSource<ActivityContext>> _handled = [];
        private readonly Dictionary<Guid, string> _failOnce = [];

        public void FailOnce(Guid caseId, string message)
        {
            lock (_failOnce)
            {
                _failOnce[caseId] = message;
            }
        }

        public Task HandleAsync(CaseCreated @event, CancellationToken ct = default)
        {
            lock (_failOnce)
            {
                if (_failOnce.Remove(@event.CaseId, out var message))
                {
                    throw new InvalidOperationException(message);
                }
            }

            Completion(@event.CaseId).TrySetResult(Activity.Current?.Context ?? default);
            return Task.CompletedTask;
        }

        public async Task<ActivityContext> WaitForAsync(Guid caseId) =>
            await Completion(caseId).Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken);

        private TaskCompletionSource<ActivityContext> Completion(Guid caseId)
        {
            lock (_handled)
            {
                if (!_handled.TryGetValue(caseId, out var completion))
                {
                    completion = new TaskCompletionSource<ActivityContext>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _handled[caseId] = completion;
                }

                return completion;
            }
        }
    }

    /// <summary>A thread-safe span list for the in-memory exporter, which adds spans as they end.</summary>
    private sealed class SpanCollection : ICollection<Activity>
    {
        private readonly List<Activity> _spans = [];

        public int Count
        {
            get
            {
                lock (_spans)
                {
                    return _spans.Count;
                }
            }
        }

        public bool IsReadOnly => false;

        public async Task<Activity> WaitForAsync(Func<Activity, bool> predicate) =>
            (await Eventually.ReturnsAsync(
                _ => Task.FromResult(Snapshot().FirstOrDefault(predicate)),
                span => span is not null,
                TimeSpan.FromSeconds(30),
                "the span is exported",
                cancellationToken: CancellationToken))!;

        public Activity Single(Func<Activity, bool> predicate) => Snapshot().Single(predicate);

        public void Add(Activity item)
        {
            lock (_spans)
            {
                _spans.Add(item);
            }
        }

        public void Clear()
        {
            lock (_spans)
            {
                _spans.Clear();
            }
        }

        public bool Contains(Activity item) => Snapshot().Contains(item);

        public void CopyTo(Activity[] array, int arrayIndex) => Snapshot().CopyTo(array, arrayIndex);

        public bool Remove(Activity item)
        {
            lock (_spans)
            {
                return _spans.Remove(item);
            }
        }

        public IEnumerator<Activity> GetEnumerator() => Snapshot().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        private List<Activity> Snapshot()
        {
            lock (_spans)
            {
                return [.. _spans];
            }
        }
    }
}
