using MessagingSpike.Consumer;
using Microsoft.Extensions.DependencyInjection;

namespace MessagingSpike.Tests;

/// <summary>Behavior 3: a poison message is retried with exponential back-off, then dead-lettered (no hot loop).</summary>
public sealed class RetryAndDeadLetterTests(MessagingFixture fx, ITestOutputHelper output)
{
    [Fact]
    public async Task PoisonMessage_RetriedWithBackoff_ThenDeadLettered()
    {
        var ct = TestContext.Current.CancellationToken;
        var attempts = fx.Consumer.Services.GetRequiredService<AttemptRecorder>();
        var expectedAttempts = 1 + MessagingFixture.RetryDelaysMs.Length;

        var intake = await fx.RegisterAsync($"{IntakeRegisteredHandler.PoisonPrefix}{Guid.NewGuid():N}"[..30]);
        var messageId = Guid.Parse((await fx.ReadTapAsync("intake-registered", intake.Id, TimeSpan.FromSeconds(30))).MessageId);

        var deadLetters = await MessagingFixture.EventuallyAsync(
            () => fx.ScalarAsync("consumerdb",
                "select count(*) from wolverine.wolverine_dead_letters where id = @id and exception_type like '%SimulatedDownstreamFailure'",
                ("id", messageId)),
            n => n > 0, TimeSpan.FromSeconds(30));
        deadLetters.ShouldBe(1);

        await Task.Delay(TimeSpan.FromSeconds(3), ct); // nothing must retry after dead-lettering
        var times = attempts.For(intake.Id);
        times.Count.ShouldBe(expectedAttempts);
        (await fx.HandledAsync(intake.Id)).ShouldBeEmpty();

        var gaps = times.Zip(times.Skip(1), (a, b) => (b - a).TotalMilliseconds).ToArray();
        output.WriteLine($"Attempts: {times.Count}; gaps (ms): {string.Join(", ", gaps.Select(g => g.ToString("F0")))}; configured back-off: {string.Join(", ", MessagingFixture.RetryDelaysMs)}");
        for (var i = 0; i < gaps.Length; i++)
        {
            gaps[i].ShouldBeGreaterThanOrEqualTo(MessagingFixture.RetryDelaysMs[i] * 0.9);
        }

        // Where did it go? With a durable inbox the broker message was already completed when it was
        // persisted, so Wolverine dead-letters into its own table, not the Service Bus $DeadLetterQueue.
        await using var dlq = fx.Broker.CreateReceiver("intake-registered", "consumer",
            new Azure.Messaging.ServiceBus.ServiceBusReceiverOptions { SubQueue = Azure.Messaging.ServiceBus.SubQueue.DeadLetter });
        var native = await dlq.PeekMessagesAsync(50, cancellationToken: ct);
        output.WriteLine($"wolverine_dead_letters rows for this intake: {deadLetters}; native Service Bus DLQ messages on consumer subscription: {native.Count}");
    }
}
