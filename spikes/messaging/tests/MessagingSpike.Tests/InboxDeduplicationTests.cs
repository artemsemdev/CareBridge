using Azure.Messaging.ServiceBus;

namespace MessagingSpike.Tests;

/// <summary>Behavior 2: the durable inbox handles a message id once, however often the broker delivers it.</summary>
public sealed class InboxDeduplicationTests(MessagingFixture fx, ITestOutputHelper output)
{
    [Fact]
    public async Task SameMessageIdDeliveredThreeTimes_HandlerRunsOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var intake = await fx.RegisterAsync($"dup-{Guid.NewGuid():N}"[..24]);
        var handled = await MessagingFixture.EventuallyAsync(() => fx.HandledAsync(intake.Id), h => h.Count > 0, TimeSpan.FromSeconds(30));
        handled.Count.ShouldBe(1);

        // Take the exact message Wolverine put on the wire (copy from the test-only "test-tap"
        // subscription) and publish two byte-identical copies, same MessageId and headers. This is what
        // an at-least-once broker does after a lock expiry or a publisher retry.
        var original = await fx.ReadTapAsync("intake-registered", intake.Id, TimeSpan.FromSeconds(30));
        output.WriteLine($"Wire message: MessageId={original.MessageId}; properties: {string.Join(", ", original.ApplicationProperties.Select(p => $"{p.Key}={p.Value}"))}");

        await using (var sender = fx.Broker.CreateSender("intake-registered"))
        {
            await sender.SendMessageAsync(new ServiceBusMessage(original), ct);
            await sender.SendMessageAsync(new ServiceBusMessage(original), ct);
        }

        // Both copies reach the consumer subscription; prove it by reading them back off the tap.
        await fx.ReadTapAsync("intake-registered", intake.Id, TimeSpan.FromSeconds(30));
        await Task.Delay(TimeSpan.FromSeconds(5), ct); // time for the consumer to receive (and discard) the copies

        var after = await fx.HandledAsync(intake.Id);
        after.Count.ShouldBe(1);
        after[0].MessageId.ToString().ShouldBe(original.MessageId, StringCompareShould.IgnoreCase);
        var inboxRows = await fx.ScalarAsync("consumerdb", "select count(*) from wolverine.wolverine_incoming_envelopes where id = @id", ("id", Guid.Parse(original.MessageId)));
        inboxRows.ShouldBe(1);
        output.WriteLine($"Delivered 3x, handled 1x; inbox holds {inboxRows} row for envelope {original.MessageId}.");
    }
}
