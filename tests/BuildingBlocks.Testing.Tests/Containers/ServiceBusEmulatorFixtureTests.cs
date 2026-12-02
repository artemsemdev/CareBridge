using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;

namespace BuildingBlocks.Testing.Tests.Containers;

public sealed class ServiceBusEmulatorFixtureTests(ServiceBusEmulatorFixture serviceBus)
    : IClassFixture<ServiceBusEmulatorFixture>
{
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(30);

    [IntegrationFact]
    public async Task Queue_SentMessage_IsReceived()
    {
        var ct = TestContext.Current.CancellationToken;
        var messageId = Guid.NewGuid().ToString();
        await using var sender = serviceBus.Client.CreateSender(ServiceBusEmulatorFixture.DefaultQueue);
        await using var receiver = serviceBus.Client.CreateReceiver(ServiceBusEmulatorFixture.DefaultQueue);
        await sender.SendMessageAsync(new ServiceBusMessage(BinaryData.FromString("queue probe")) { MessageId = messageId }, ct);

        var received = await receiver.ReceiveMessageAsync(ReceiveTimeout, ct);

        received.ShouldNotBeNull();
        received.ShouldSatisfyAllConditions(
            () => received.MessageId.ShouldBe(messageId),
            () => received.Body.ToString().ShouldBe("queue probe"));
        await receiver.CompleteMessageAsync(received, ct);
    }

    [IntegrationFact]
    public async Task Topic_PublishedMessage_ReachesSubscription()
    {
        var ct = TestContext.Current.CancellationToken;
        var correlationId = Guid.NewGuid().ToString();
        await using var sender = serviceBus.Client.CreateSender(ServiceBusEmulatorFixture.DefaultTopic);
        await using var receiver = serviceBus.Client.CreateReceiver(
            ServiceBusEmulatorFixture.DefaultTopic, ServiceBusEmulatorFixture.DefaultSubscription);
        await sender.SendMessageAsync(new ServiceBusMessage("topic probe") { CorrelationId = correlationId }, ct);

        var received = await receiver.ReceiveMessageAsync(ReceiveTimeout, ct);

        received.ShouldNotBeNull();
        received.CorrelationId.ShouldBe(correlationId);
        await receiver.CompleteMessageAsync(received, ct);
    }
}
