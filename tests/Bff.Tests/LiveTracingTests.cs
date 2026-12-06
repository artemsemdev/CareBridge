using System.Diagnostics;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Security;
using Coordination.Contracts;

namespace Bff.Tests;

/// <summary>
/// The live relay's spans (#301): a message from the BFF's subscription is a consumer span in the trace of the span that
/// published the event, and each SignalR push a span under it. The spans are read from the tracer provider that
/// ServiceDefaults builds in the real BFF host, so they are the ones the dashboard receives.
/// </summary>
public sealed class LiveTracingTests(LiveTracingHost host) : IClassFixture<LiveTracingHost>
{
    private static readonly string TaskAssignedTopic = LiveEvents.TopicOf(typeof(TaskAssigned));

    [Fact]
    public async Task AMessage_IsAConsumerSpan_InThePublishersTrace()
    {
        var (publisher, traceParent) = LiveMessages.NewPublisherSpan();
        var message = LiveMessages.Of(LiveEvents.TaskAssigned(Guid.NewGuid()), new Dictionary<string, object>
        {
            [LiveTracing.WolverineParentIdProperty] = traceParent,
        });

        await host.Listener.HandleAsync(TaskAssignedTopic, message);

        var consumer = host.Spans.Of(publisher.TraceId).Where(span => span.Kind == ActivityKind.Consumer).ShouldHaveSingleItem();
        consumer.Source.Name.ShouldBe(LiveTracing.ActivitySourceName);
        consumer.DisplayName.ShouldBe($"process {TaskAssignedTopic}");
        consumer.ParentSpanId.ShouldBe(publisher.SpanId);
        consumer.HasRemoteParent.ShouldBeTrue();
        consumer.Status.ShouldBe(ActivityStatusCode.Unset);
        consumer.GetTagItem("messaging.system").ShouldBe("servicebus");
        consumer.GetTagItem("messaging.operation.type").ShouldBe("process");
        consumer.GetTagItem("messaging.destination.name").ShouldBe(TaskAssignedTopic);
        consumer.GetTagItem("messaging.destination.subscription.name").ShouldBe(LiveEventTopics.Subscription);
        consumer.GetTagItem("messaging.message.id").ShouldBe(message.MessageId);
        consumer.GetTagItem(LiveTracing.PushesTag).ShouldBe(2);

        // Azure Monitor builds a consumer span's URL from these; without one the availability SLO's KQL tells the span
        // from the BFF's HTTP requests (infra/azure/slo-alerts).
        consumer.GetTagItem("server.address").ShouldBeNull();
        consumer.GetTagItem("net.peer.name").ShouldBeNull();
    }

    [Fact]
    public async Task EachPush_IsAChildSpan_WithItsMethodAndAudience_ButNoUser()
    {
        var (publisher, traceParent) = LiveMessages.NewPublisherSpan();
        var assigned = LiveEvents.TaskAssigned(Guid.NewGuid());
        var message = LiveMessages.Of(assigned, new Dictionary<string, object> { [LiveTracing.WolverineParentIdProperty] = traceParent });

        await host.Listener.HandleAsync(TaskAssignedTopic, message);

        var spans = host.Spans.Of(publisher.TraceId);
        var consumer = spans.Where(span => span.Kind == ActivityKind.Consumer).ShouldHaveSingleItem();
        var pushes = spans.Where(span => span.Kind == ActivityKind.Producer).ToList();
        pushes.Count.ShouldBe(2, "the role copy and the assignee's own");
        pushes.ShouldAllBe(push => push.ParentSpanId == consumer.SpanId && push.Source.Name == LiveTracing.ActivitySourceName);
        pushes.ShouldAllBe(push => push.DisplayName == $"push {LiveMethods.TaskChanged}" && (string?)push.GetTagItem(LiveTracing.MethodTag) == LiveMethods.TaskChanged);

        var readers = LiveGroups.WithPermission(Permissions.Coordination.Read);
        pushes[0].GetTagItem(LiveTracing.AudienceTag).ShouldBeOfType<string[]>().ShouldBe(readers);
        pushes[0].GetTagItem(LiveTracing.GroupCountTag).ShouldBe(readers.Count);
        pushes[1].GetTagItem(LiveTracing.AudienceTag).ShouldBeOfType<string[]>().ShouldBe(["user-id"]);
        pushes[1].GetTagItem(LiveTracing.GroupCountTag).ShouldBe(1);

        // No id of the event and no user is on a span: only the topic, the message id, methods and roles.
        string[] ids = [assigned.TaskId.ToString(), assigned.CaseId.ToString(), assigned.AssigneeUserId.ToString()];
        var values = spans.SelectMany(span => span.TagObjects)
            .SelectMany(tag => tag.Value is string[] array ? array : [tag.Value?.ToString() ?? string.Empty]);
        values.ShouldAllBe(value => !ids.Any(id => value.Contains(id, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task AMessageWithoutATraceContext_StartsANewTrace_NotTheAmbientOne()
    {
        using var ambient = new Activity("processor receive loop").Start();
        var message = LiveMessages.Of(LiveEvents.TaskAssigned(Guid.NewGuid()));

        await host.Listener.HandleAsync(TaskAssignedTopic, message);

        var consumer = host.Spans.WithTag("messaging.message.id", message.MessageId).ShouldHaveSingleItem();
        consumer.TraceId.ShouldNotBe(ambient.TraceId);
        consumer.ParentSpanId.ShouldBe(default);
        host.Spans.Of(consumer.TraceId).Count(span => span.Kind == ActivityKind.Producer).ShouldBe(2);
        Activity.Current.ShouldBeSameAs(ambient);
    }

    [Fact]
    public async Task AMalformedMessage_IsAFailedSpan_AndIsDeadLettered()
    {
        var (publisher, traceParent) = LiveMessages.NewPublisherSpan();
        var message = Azure.Messaging.ServiceBus.ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromString("""{"taskId":"not-a-guid"}"""),
            messageId: Guid.NewGuid().ToString(),
            properties: new Dictionary<string, object> { [LiveTracing.WolverineParentIdProperty] = traceParent });
        var receiver = new RecordingReceiver();

        await host.Listener.HandleAsync(TaskAssignedTopic, message, receiver);

        receiver.DeadLettered[message.MessageId].ShouldBe("MalformedEvent");
        var consumer = host.Spans.Of(publisher.TraceId).ShouldHaveSingleItem();
        consumer.Status.ShouldBe(ActivityStatusCode.Error);
        consumer.GetTagItem("error.type").ShouldBe(typeof(System.Text.Json.JsonException).FullName);
        consumer.StatusDescription.ShouldNotBeNull().ShouldNotContain("not-a-guid");
    }

    [Fact]
    public void ParentOf_PrefersWolverinesParentId_OverTheAzureSdksProperties()
    {
        var (wolverine, parentId) = LiveMessages.NewPublisherSpan();
        var (_, traceParent) = LiveMessages.NewPublisherSpan();
        var (_, diagnosticId) = LiveMessages.NewPublisherSpan();

        var parent = LiveTracing.ParentOf(new Dictionary<string, object>
        {
            [LiveTracing.DiagnosticIdProperty] = diagnosticId,
            [LiveTracing.TraceParentProperty] = traceParent,
            [LiveTracing.WolverineParentIdProperty] = parentId,
        });

        parent.TraceId.ShouldBe(wolverine.TraceId);
        parent.SpanId.ShouldBe(wolverine.SpanId);
        parent.IsRemote.ShouldBeTrue();
    }

    [Fact]
    public void ParentOf_FallsBackToTraceparent_WithItsTracestate_ThenToDiagnosticId()
    {
        var (sdk, traceParent) = LiveMessages.NewPublisherSpan();
        var (legacy, diagnosticId) = LiveMessages.NewPublisherSpan();

        var parent = LiveTracing.ParentOf(new Dictionary<string, object>
        {
            [LiveTracing.TraceParentProperty] = traceParent,
            [LiveTracing.TraceStateProperty] = "carebridge=synthetic",
            [LiveTracing.DiagnosticIdProperty] = diagnosticId,
        });
        parent.SpanId.ShouldBe(sdk.SpanId);
        parent.TraceState.ShouldBe("carebridge=synthetic");

        LiveTracing.ParentOf(new Dictionary<string, object> { [LiveTracing.DiagnosticIdProperty] = diagnosticId }).SpanId.ShouldBe(legacy.SpanId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("|4bf92f3577b34da6.1.")]
    [InlineData("not a traceparent")]
    public void ParentOf_IsNone_WithoutAW3CTraceContext(string? value)
    {
        var properties = new Dictionary<string, object>();
        if (value is not null)
        {
            properties[LiveTracing.WolverineParentIdProperty] = value;
            properties[LiveTracing.DiagnosticIdProperty] = value;
        }

        LiveTracing.ParentOf(properties).ShouldBe(default);
    }

    [Theory]
    [InlineData("role:CareCoordinator", "role:CareCoordinator")]
    [InlineData("user:2b0a3f9e-synthetic-subject", "user")]
    [InlineData("user-id:7d4c1e2a-0000-4000-8000-000000000001", "user-id")]
    [InlineData("something-else", "other")]
    public void Audience_NamesRoleGroups_ButNotUsers(string group, string expected) =>
        LiveGroups.Audience(group).ShouldBe(expected);
}
