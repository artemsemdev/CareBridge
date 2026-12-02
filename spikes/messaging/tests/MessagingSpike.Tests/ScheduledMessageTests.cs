namespace MessagingSpike.Tests;

/// <summary>Behavior 4: a message scheduled through the outbox is delivered no earlier than its due time.</summary>
public sealed class ScheduledMessageTests(MessagingFixture fx, ITestOutputHelper output)
{
    [Fact]
    public async Task FollowUpScheduledFiveSecondsAhead_DeliveredAtDueTime()
    {
        var ct = TestContext.Current.CancellationToken;
        const int delaySeconds = 5;
        var intake = await fx.RegisterAsync($"sched-{Guid.NewGuid():N}"[..24], followUpAfterSeconds: delaySeconds);
        var dueAt = intake.RegisteredAt.AddSeconds(delaySeconds);

        // The immediate event arrives right away; the follow-up must not.
        await MessagingFixture.EventuallyAsync(() => fx.HandledAsync(intake.Id), h => h.Count > 0, TimeSpan.FromSeconds(30));
        (await fx.HandledAsync(intake.Id)).ShouldNotContain(h => h.EventType == "IntakeFollowUpDue");

        var handled = await MessagingFixture.EventuallyAsync(
            () => fx.HandledAsync(intake.Id), h => h.Any(x => x.EventType == "IntakeFollowUpDue"), TimeSpan.FromSeconds(60));
        var followUp = handled.Single(x => x.EventType == "IntakeFollowUpDue");

        followUp.DueAt.ShouldBe(dueAt);
        followUp.HandledAt.ShouldBeGreaterThanOrEqualTo(dueAt.AddMilliseconds(-500)); // small clock tolerance (broker container clock)
        followUp.HandledAt.ShouldBeLessThan(dueAt.AddSeconds(20));

        var wire = await fx.ReadTapAsync("intake-follow-up-due", intake.Id, TimeSpan.FromSeconds(30));
        output.WriteLine($"Registered {intake.RegisteredAt:HH:mm:ss.fff}, due {dueAt:HH:mm:ss.fff}, handled {followUp.HandledAt:HH:mm:ss.fff} " +
                         $"(+{(followUp.HandledAt - dueAt).TotalMilliseconds:F0} ms). Broker ScheduledEnqueueTime={wire.ScheduledEnqueueTime:HH:mm:ss.fff}, EnqueuedTime={wire.EnqueuedTime:HH:mm:ss.fff}");
    }
}
