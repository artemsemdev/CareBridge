using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MessagingSpike.Intake;

namespace MessagingSpike.Tests;

/// <summary>
/// Behavior 1: the business row and the event commit atomically (transactional outbox), and an event
/// committed while the broker is down is relayed once the broker is reachable again.
/// </summary>
public sealed class AtomicPublishTests(MessagingFixture fx, ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Register_Committed_EventDeliveredOnceAndOutboxDrained()
    {
        var intake = await fx.RegisterAsync(NewReference());

        var handled = await MessagingFixture.EventuallyAsync(() => fx.HandledAsync(intake.Id), h => h.Count > 0, Timeout);

        handled.Count.ShouldBe(1);
        handled[0].EventType.ShouldBe("IntakeRegistered");
        var pending = await MessagingFixture.EventuallyAsync(
            () => fx.ScalarAsync("intakedb", "select count(*) from wolverine.wolverine_outgoing_envelopes"), n => n == 0, Timeout);
        pending.ShouldBe(0);
        output.WriteLine($"Intake {intake.Id} handled by the consumer as message {handled[0].MessageId}; outbox drained.");
    }

    [Fact]
    public async Task Register_TransactionRolledBack_NoEventPublished()
    {
        var reference = NewReference();
        await fx.RegisterAsync(reference);

        // Same reference again: the unique index fails the INSERT, so the whole transaction (intake row
        // + outbox row) rolls back. In v0.6 the publish happened after the commit, in a separate step.
        var duplicate = await fx.IntakeClient.PostAsJsonAsync("/intakes", new RegisterIntake(reference, null), TestContext.Current.CancellationToken);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await MessagingFixture.EventuallyAsync(() => fx.HandledByReferenceAsync(reference), h => h.Count > 0, Timeout);
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken); // give a phantom event time to show up

        (await fx.HandledByReferenceAsync(reference)).Count.ShouldBe(1);
        (await fx.ScalarAsync("intakedb", "select count(*) from intake.intakes where \"Reference\" = @r", ("r", reference))).ShouldBe(1);
        output.WriteLine($"Second POST for {reference} returned 409; consumer saw exactly one IntakeRegistered for it.");
    }

    [Fact]
    public async Task Register_BrokerUnavailable_EventKeptInOutboxAndRelayedAfterRecovery()
    {
        const string database = "intakedb_outage";
        await fx.CreateDatabaseAsync(database);

        // Broker "down": point the intake service at a port where nothing listens.
        var deadBroker = Regex.Replace(fx.BrokerConnectionString, @"(Endpoint=sb://[^:;/]+)(:\d+)?", "$1:1");
        var withoutBroker = fx.StartIntake(database, deadBroker, brokerTryTimeoutSeconds: 2);
        await withoutBroker.StartAsync(TestContext.Current.CancellationToken);
        using var client = new HttpClient { BaseAddress = new Uri(withoutBroker.Urls.First()) };

        var intake = await fx.RegisterAsync(NewReference(), client: client);   // 201: the commit does not need the broker

        await Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var stuck = await fx.ScalarAsync(database, "select count(*) from wolverine.wolverine_outgoing_envelopes");
        stuck.ShouldBeGreaterThan(0);
        (await fx.HandledAsync(intake.Id)).ShouldBeEmpty();
        output.WriteLine($"Broker unreachable: intake {intake.Id} committed, {stuck} envelope(s) waiting in the outbox.");

        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            await withoutBroker.StopAsync(stop.Token);
        }
        await withoutBroker.DisposeAsync();

        // Broker "back": a new instance over the same database recovers and relays the persisted envelope.
        var recovered = fx.StartIntake(database, fx.BrokerConnectionString);
        await recovered.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var handled = await MessagingFixture.EventuallyAsync(() => fx.HandledAsync(intake.Id), h => h.Count > 0, TimeSpan.FromSeconds(90));
            handled.Count.ShouldBe(1);
            var pending = await MessagingFixture.EventuallyAsync(
                () => fx.ScalarAsync(database, "select count(*) from wolverine.wolverine_outgoing_envelopes"), n => n == 0, Timeout);
            pending.ShouldBe(0);
            output.WriteLine($"After recovery the outbox relayed the event; consumer handled it at {handled[0].HandledAt:O}.");
        }
        finally
        {
            await recovered.StopAsync(CancellationToken.None);
            await recovered.DisposeAsync();
        }
    }

    private static string NewReference() => $"ref-{Guid.NewGuid():N}"[..24];
}
