using System.Net;
using System.Net.Http.Json;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Messaging.Sample.Producer;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// The transactional outbox: the business row and its event commit together, a rollback publishes nothing, and an
/// event committed while the broker is down is delivered once it is back (#39 AC1).
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OutboxTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Commit_DeliversTheEventOnce_AndDrainsTheOutbox()
    {
        var intake = await fixture.RegisterAsync(Reference.New("commit"));

        var handled = await Eventually.ReturnsAsync(ct => fixture.HandledAsync(intake.Id, ct), h => h.Count > 0, Timeout, "the consumer handles the event", cancellationToken: CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken); // a second delivery would show up here

        (await fixture.HandledAsync(intake.Id, CancellationToken)).Count.ShouldBe(1);
        handled[0].MessageType.ShouldBe("carebridge.sample-producer.intake-registered.v1");
        await Eventually.UntilAsync(async _ => await MessagingFixture.ScalarAsync(fixture.ProducerDatabase, Outbox) == 0, Timeout, "the outbox drains", cancellationToken: CancellationToken);
        output.WriteLine($"Intake {intake.Id}: handled once as message {handled[0].MessageId}; outbox drained.");
    }

    [IntegrationFact]
    public async Task Rollback_PublishesNothing()
    {
        var reference = Reference.New("rollback");
        await fixture.RegisterAsync(reference);

        // The same reference again: the unique index fails the INSERT, so the transaction that holds the intake row and
        // its outbox row rolls back.
        using var duplicate = await fixture.ProducerClient.PostAsJsonAsync("/intakes", new RegisterIntake(reference), CancellationToken);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await Eventually.UntilAsync(async ct => (await fixture.HandledByReferenceAsync(reference, ct)).Count > 0, Timeout, "the first event arrives", cancellationToken: CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken); // time for a phantom second event to show up

        (await fixture.HandledByReferenceAsync(reference, CancellationToken)).Count.ShouldBe(1);
        (await MessagingFixture.ScalarAsync(fixture.ProducerDatabase, "select count(*) from intakes where reference_code = @r", ("r", reference))).ShouldBe(1);
        output.WriteLine($"Second POST for {reference} returned 409; the consumer saw exactly one event for it.");
    }

    [IntegrationFact]
    public async Task BrokerDown_CommitSucceeds_AndTheEventIsDeliveredAfterRecovery()
    {
        var database = await fixture.CreateProducerDatabaseAsync("producer_outage");
        await using var proxy = new BrokerProxy(fixture.BrokerConnectionString);
        var producer = await fixture.StartProducerAsync(database, proxy.ConnectionString);
        using var client = new HttpClient { BaseAddress = new Uri(producer.Urls.First()) };

        // The broker goes away for this producer: open AMQP connections drop and new ones are refused.
        proxy.Cut();
        var intake = await fixture.RegisterAsync(Reference.New("outage"), client: client);
        output.WriteLine($"Broker down: POST /intakes returned 201 for intake {intake.Id}.");

        await Task.Delay(TimeSpan.FromSeconds(5), CancellationToken);
        var waiting = await MessagingFixture.ScalarAsync(database, Outbox);
        waiting.ShouldBeGreaterThan(0);
        (await MessagingFixture.ScalarAsync(database, "select count(*) from intakes where id = @id", ("id", intake.Id))).ShouldBe(1);
        (await fixture.HandledAsync(intake.Id, CancellationToken)).ShouldBeEmpty();
        output.WriteLine($"After 5 s without a broker: intake row committed, {waiting} envelope(s) waiting in the outbox, nothing delivered.");

        // The broker comes back. The same producer process, never restarted, relays the persisted envelope.
        proxy.Restore();
        var handled = await Eventually.ReturnsAsync(ct => fixture.HandledAsync(intake.Id, ct), h => h.Count > 0, TimeSpan.FromSeconds(120), "the outbox relays after recovery", TimeSpan.FromMilliseconds(500), CancellationToken);
        await Eventually.UntilAsync(async _ => await MessagingFixture.ScalarAsync(database, Outbox) == 0, Timeout, "the outbox drains", cancellationToken: CancellationToken);

        handled.Count.ShouldBe(1);
        output.WriteLine($"Broker back: the consumer handled intake {intake.Id} once at {handled[0].HandledAt:O}; outbox drained. No event lost.");
    }
}
