using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;

namespace BuildingBlocks.Messaging.Tests;

/// <summary><c>IIntegrationEventPublisher.ScheduleAsync</c>: the event is committed now and delivered at the given time.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SchedulingTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private const string FollowUpType = "carebridge.sample-producer.intake-follow-up-due.v1";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ScheduledEvent_IsDeliveredNotBeforeItsTime()
    {
        const int delaySeconds = 6;
        var intake = await fixture.RegisterAsync(Reference.New("scheduled"), followUpAfterSeconds: delaySeconds);
        var dueAt = intake.RegisteredAt.AddSeconds(delaySeconds);

        // The registration event comes at once; the follow-up waits.
        await Eventually.UntilAsync(async ct => (await fixture.HandledAsync(intake.Id, ct)).Count > 0, TimeSpan.FromSeconds(30), "the registration arrives", cancellationToken: CancellationToken);
        (await fixture.HandledAsync(intake.Id, CancellationToken)).ShouldNotContain(handled => handled.MessageType == FollowUpType);

        var all = await Eventually.ReturnsAsync(
            ct => fixture.HandledAsync(intake.Id, ct),
            handled => handled.Any(h => h.MessageType == FollowUpType),
            TimeSpan.FromSeconds(60),
            "the scheduled follow-up arrives",
            TimeSpan.FromMilliseconds(250),
            CancellationToken);

        var followUp = all.Single(handled => handled.MessageType == FollowUpType);
        // PostgreSQL stores microseconds; .NET clocks on Linux tick in 100 ns, so the round trip may drop the last digit.
        followUp.DueAt.ShouldNotBeNull().ShouldBe(dueAt, TimeSpan.FromMilliseconds(1));
        followUp.HandledAt.ShouldBeGreaterThanOrEqualTo(dueAt - TimeSpan.FromMilliseconds(500), "the broker may round the scheduled time");
        output.WriteLine($"Registered {intake.RegisteredAt:O}; follow-up due {dueAt:O}; handled {followUp.HandledAt:O} ({(followUp.HandledAt - intake.RegisteredAt).TotalSeconds:F1} s later).");
    }
}
