using Azure.Messaging.ServiceBus;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>The durable inbox handles a message id once, however often the broker delivers it (#39 AC3).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class InboxTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task SameMessageIdDeliveredThreeTimes_IsHandledOnce()
    {
        var intake = await fixture.RegisterAsync(Reference.New("duplicate"));
        await Eventually.UntilAsync(async ct => (await fixture.HandledAsync(intake.Id, ct)).Count > 0, Timeout, "the first delivery is handled", cancellationToken: CancellationToken);

        // The exact message the producer put on the wire, copied from the test tap, sent twice more with the same
        // MessageId and properties: what an at-least-once broker does after a lock expiry or a publisher retry.
        var original = await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, Timeout);
        await using (var sender = fixture.Broker.CreateSender(MessagingFixture.IntakeRegisteredTopic))
        {
            await sender.SendMessageAsync(new ServiceBusMessage(original), CancellationToken);
            await sender.SendMessageAsync(new ServiceBusMessage(original), CancellationToken);
        }

        // Both copies reached the topic (the tap sees at least one of them), so the consumer's subscription got them too.
        var copy = await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, Timeout);
        copy.MessageId.ShouldBe(original.MessageId);
        await Task.Delay(TimeSpan.FromSeconds(5), CancellationToken); // time for the consumer to receive and discard the copies

        var handled = await fixture.HandledAsync(intake.Id, CancellationToken);
        handled.Count.ShouldBe(1);
        handled[0].MessageId.ToString().ShouldBe(original.MessageId, StringCompareShould.IgnoreCase);
        var inboxRows = await MessagingFixture.ScalarAsync(
            fixture.ConsumerDatabase,
            "select count(*) from wolverine.wolverine_incoming_envelopes where id = @id",
            ("id", Guid.Parse(original.MessageId)));
        inboxRows.ShouldBe(1);
        output.WriteLine($"Message {original.MessageId} delivered 3 times, handled once; the inbox holds {inboxRows} row for it.");
    }
}
