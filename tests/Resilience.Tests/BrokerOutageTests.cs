using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Contracts;
using Resilience.Tests.Infrastructure;

namespace Resilience.Tests;

/// <summary>
/// Scenario 1 (#92): the broker goes away while coordinators open cases. Intake keeps working, because each case and
/// its events commit together in PostgreSQL (the outbox); the events wait there and leave once the broker is back,
/// every one of them, each with one message id.
/// </summary>
[Collection(ResilienceTestGroup.Name)]
public sealed class BrokerOutageTests(ResilienceFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task BrokerDownDuringIntake_CasesAreAccepted_AndEveryEventIsDeliveredOnceAfterRecovery()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var caseIds = new List<Guid>();
        try
        {
            fixture.Broker.Cut();
            for (var index = 0; index < 3; index++)
            {
                using var response = await ResilienceFixture.PostCaseAsync(client, $"PT-92010{index}");
                caseIds.Add(await ResilienceFixture.CaseIdAsync(response));
            }

            output.WriteLine($"Broker down: 3 intakes accepted with 201 ({string.Join(", ", caseIds)}).");

            // Nothing reaches the broker while it is away; the events wait in the outbox, committed with the cases.
            var duringOutage = await fixture.ReadAllAsync<CaseOpened>(e => caseIds.Contains(e.CaseId), TimeSpan.FromSeconds(5));
            duringOutage.ShouldBeEmpty("no event can leave while the broker is down");
            var waiting = await fixture.ScalarAsync(Outbox);
            waiting.ShouldBeGreaterThanOrEqualTo(caseIds.Count * 2, "each case's events wait in the outbox");
            output.WriteLine($"After 5 s without a broker: {waiting} envelope(s) in the outbox, nothing on the wire.");
        }
        finally
        {
            fixture.Broker.Restore();
        }

        // The broker is back. The same API process, never restarted, relays every persisted envelope.
        foreach (var caseId in caseIds)
        {
            await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId, TimeSpan.FromSeconds(120));
        }

        await Eventually.UntilAsync(
            async _ => await fixture.ScalarAsync(Outbox) == 0,
            TimeSpan.FromSeconds(60),
            "the outbox drains",
            cancellationToken: CancellationToken);

        var opened = await fixture.ReadAllAsync<CaseOpened>(e => caseIds.Contains(e.CaseId), TimeSpan.FromSeconds(3));
        var activated = await fixture.ReadAllAsync<CarePlanActivated>(e => caseIds.Contains(e.CaseId), TimeSpan.FromSeconds(1));
        foreach (var caseId in caseIds)
        {
            DeliveredOnce(opened.Where(tapped => tapped.Event.CaseId == caseId).Select(tapped => tapped.Message.MessageId), $"case-opened of {caseId}");
            DeliveredOnce(activated.Where(tapped => tapped.Event.CaseId == caseId).Select(tapped => tapped.Message.MessageId), $"care-plan-activated of {caseId}");
        }

        output.WriteLine($"Broker back: case-opened and care-plan-activated delivered for all {caseIds.Count} cases, each once; outbox drained. No event lost.");
    }

    /// <summary>
    /// At least once on the wire, and every copy with one message id (a relay after a lost acknowledgement), so each
    /// consumer's inbox handles it once.
    /// </summary>
    private static void DeliveredOnce(IEnumerable<string> messageIds, string what)
    {
        var ids = messageIds.ToList();
        ids.ShouldNotBeEmpty($"{what} was delivered");
        ids.Distinct(StringComparer.Ordinal).Count().ShouldBe(1, $"{what} has one message id, so consumers handle it once");
    }
}
