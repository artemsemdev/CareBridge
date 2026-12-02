using System.Globalization;
using Azure.Messaging.ServiceBus;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Messaging.Sample.Consumer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// The error policy: a transient failure is retried with exponential back-off and then dead-lettered (#39 AC2); a
/// non-transient one is dead-lettered at once; dead letters show up in the health check.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class ErrorPolicyTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private const string DeadLetters = "select count(*) from wolverine.wolverine_dead_letters where id = @id and exception_type like @type";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task PoisonMessage_IsAttemptedThreeTimesWithExponentialBackOff_ThenDeadLettered()
    {
        var attempts = fixture.Consumer.Services.GetRequiredService<AttemptRecorder>();
        var intake = await fixture.RegisterAsync(Reference.New(IntakeRegisteredHandler.PoisonPrefix.TrimEnd('-')));
        var messageId = Guid.Parse((await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, Timeout)).MessageId);

        await Eventually.UntilAsync(
            async _ => await MessagingFixture.ScalarAsync(fixture.ConsumerDatabase, DeadLetters, ("id", messageId), ("type", $"%{nameof(SimulatedDownstreamException)}")) == 1,
            Timeout,
            "the poison message is dead-lettered",
            cancellationToken: CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken); // nothing may retry after dead-lettering

        var times = attempts.For(intake.Id);
        var gaps = times.Zip(times.Skip(1), (first, second) => second - first).ToArray();
        output.WriteLine(
            $"Message {messageId}: {times.Count} attempts; gaps {string.Join(", ", gaps.Select(gap => gap.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms"))}; "
            + $"configured back-off {string.Join(", ", MessagingFixture.RetryDelays.Select(delay => delay.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms"))}; "
            + "then 1 row in wolverine_dead_letters.");

        times.Count.ShouldBe(3);
        gaps[0].ShouldBeGreaterThanOrEqualTo(MessagingFixture.RetryDelays[0] * 0.9);
        gaps[1].ShouldBeGreaterThanOrEqualTo(MessagingFixture.RetryDelays[1] * 0.9);
        gaps[1].ShouldBeGreaterThan(gaps[0], "the back-off grows");
        (await fixture.HandledAsync(intake.Id, CancellationToken)).ShouldBeEmpty();

        // With the durable inbox the broker message was completed when it was persisted, so Wolverine dead-letters into
        // its own table. Nothing was re-published to the topic: the tap saw the original only.
        await using var tap = fixture.Broker.CreateReceiver(MessagingFixture.IntakeRegisteredTopic, MessagingFixture.TapSubscription);
        (await tap.PeekMessagesAsync(50, cancellationToken: CancellationToken)).ShouldNotContain(message => message.MessageId == messageId.ToString());
    }

    [IntegrationFact]
    public async Task NonTransientFailure_IsDeadLetteredWithoutRetries()
    {
        var attempts = fixture.Consumer.Services.GetRequiredService<AttemptRecorder>();
        var intake = await fixture.RegisterAsync(Reference.New(IntakeRegisteredHandler.InvalidPrefix.TrimEnd('-')));
        var messageId = Guid.Parse((await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, Timeout)).MessageId);

        await Eventually.UntilAsync(
            async _ => await MessagingFixture.ScalarAsync(fixture.ConsumerDatabase, DeadLetters, ("id", messageId), ("type", "%NonTransientMessageException")) == 1,
            Timeout,
            "the invalid message is dead-lettered",
            cancellationToken: CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken);

        attempts.For(intake.Id).Count.ShouldBe(1);
        output.WriteLine($"Message {messageId}: 1 attempt, then dead-lettered (NonTransientMessageException).");
    }

    [IntegrationFact]
    public async Task DeadLetters_MakeTheHealthCheckDegraded_AndAreCounted()
    {
        var intake = await fixture.RegisterAsync(Reference.New(IntakeRegisteredHandler.InvalidPrefix.TrimEnd('-')));
        await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, Timeout);

        var health = fixture.Consumer.Services.GetRequiredService<HealthCheckService>();
        var report = await Eventually.ReturnsAsync(
            ct => health.CheckHealthAsync(check => check.Name == DeadLetterHealthCheck.Name, ct),
            result => result.Status == HealthStatus.Degraded,
            Timeout,
            "the dead-letter health check reports the dead letter",
            TimeSpan.FromMilliseconds(500),
            CancellationToken);

        var counts = fixture.Consumer.Services.GetRequiredService<DeadLetterState>().Latest.ShouldNotBeNull();
        counts.Wolverine.ShouldBeGreaterThan(0);
        counts.ServiceBus.Keys.ShouldContain(key => key.Contains(MessagingFixture.IntakeRegisteredTopic, StringComparison.Ordinal));
        output.WriteLine($"Health check '{DeadLetterHealthCheck.Name}': {report.Status}; {report.Entries[DeadLetterHealthCheck.Name].Description}");

        // The native dead-letter sub-queues the monitor peeks are empty: the durable inbox keeps dead letters in the database.
        await using var nativeDeadLetters = fixture.Broker.CreateReceiver(
            MessagingFixture.IntakeRegisteredTopic,
            "sample-consumer",
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        output.WriteLine($"Native DLQ messages on {MessagingFixture.IntakeRegisteredTopic}/sample-consumer: {(await nativeDeadLetters.PeekMessagesAsync(50, cancellationToken: CancellationToken)).Count}");
    }
}
