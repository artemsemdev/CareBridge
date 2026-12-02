using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CareBridge.BuildingBlocks.Observability.Tracing;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Eventing;
using RabbitMQ.Client;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The legacy RabbitMQ hop (finding F8): the consumer span is a child of the producer span, so one trace runs from the
/// request that published an event into the handler. Spans are exported through the real ServiceDefaults OpenTelemetry
/// pipeline to an in-memory exporter, which also proves that ServiceDefaults registers the <c>CareBridge.*</c> sources.
/// </summary>
public sealed class RabbitMqTracePropagationTests(RabbitMqFixture broker, ITestOutputHelper output) : IClassFixture<RabbitMqFixture>
{
    private const string Exchange = EventBusTopology.ExchangeName;

    // Synthetic only (ADR-010). Used to prove that payload values never reach span attributes.
    private const string SyntheticPatientName = "Synthetic Testpatient";
    private const string SyntheticDiagnosis = "Synthetic diagnosis description";

    private static readonly ActivitySource TestSource = new(LegacyApp.TestSourceName);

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

        // The first delivery fails and is retried through the retry queue; the retry succeeds. Both continue the
        // producer's trace.
        var handled = await app.Handler.WaitForAsync(caseCreated.CaseId);
        await app.Spans.WaitForAsync(span => span.SpanId == handled.SpanId);
        // Every host's tracer provider sees every CareBridge span in the process, so the span is picked by message id.
        var failed = await app.Spans.WaitForAsync(span =>
            span.Kind == ActivityKind.Consumer
            && span.Status == ActivityStatusCode.Error
            && Equals(span.GetTagItem(MessagingAttributes.MessageId), caseCreated.EventId.ToString()));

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
}
