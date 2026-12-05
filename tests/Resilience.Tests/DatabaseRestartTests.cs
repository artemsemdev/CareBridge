using System.Diagnostics;
using System.Net;
using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Contracts;
using Coordination.Contracts;
using Resilience.Tests.Infrastructure;

namespace Resilience.Tests;

/// <summary>
/// Scenario 2 (#92): PostgreSQL restarts under a running API, with events waiting in the outbox and an event arriving
/// for the inbox. While it is down, requests fail fast with a 503 problem that says when to retry; after it is back,
/// the outbox delivers what it held, the event that arrived during the outage is handled once, and requests work again,
/// all without restarting the API.
/// </summary>
[Collection(ResilienceTestGroup.Name)]
public sealed class DatabaseRestartTests(ResilienceFixture fixture, ITestOutputHelper output)
{
    private const string Call = "follow-up-call-48h";
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task DatabaseRestart_RequestsFailFastWith503_ThenTheOutboxAndTheInboxCatchUp_WithoutLossOrDuplicates()
    {
        using var client = fixture.CreateClient(Personas.Cora);

        // A case whose follow-up call coordination will complete while the database is down.
        using var first = await ResilienceFixture.PostCaseAsync(client, "PT-920201");
        var caseA = await ResilienceFixture.CaseIdAsync(first);
        var call = (await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseA)).Event.Milestones.Single(m => m.MilestoneCode == Call);

        // A case whose events are still in the outbox when the database goes down: the broker is away for a moment.
        Guid caseB;
        Guid taskCompletedId;
        try
        {
            fixture.Broker.Cut();
            using var second = await ResilienceFixture.PostCaseAsync(client, "PT-920202");
            caseB = await ResilienceFixture.CaseIdAsync(second);
            (await fixture.ScalarAsync(Outbox)).ShouldBeGreaterThan(0, "case B's events wait in the outbox");

            await fixture.StopDatabaseAsync();
            output.WriteLine($"PostgreSQL stopped with case B ({caseB})'s events in the outbox.");
        }
        finally
        {
            fixture.Broker.Restore();
        }

        try
        {
            // Requests fail fast and say when to retry; nothing hangs on the missing database.
            var stopwatch = Stopwatch.StartNew();
            using var duringOutage = await ResilienceFixture.PostCaseAsync(client, "PT-920203");
            stopwatch.Stop();
            duringOutage.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, await duringOutage.Content.ReadAsStringAsync(CancellationToken));
            duringOutage.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
            duringOutage.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeGreaterThan(TimeSpan.Zero);
            using (var problem = JsonDocument.Parse(await duringOutage.Content.ReadAsStringAsync(CancellationToken)))
            {
                problem.RootElement.GetProperty("status").GetInt32().ShouldBe(503);
                problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
            }

            stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10), "the request fails fast");
            output.WriteLine($"Database down: POST /cases answered 503 problem+json with Retry-After in {stopwatch.ElapsedMilliseconds} ms.");

            // Coordination completes the task meanwhile; care-management's inbox cannot store it yet.
            taskCompletedId = await fixture.SendAsync(new TaskCompleted(Guid.CreateVersion7(), caseA, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId));
            await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken);
        }
        finally
        {
            await fixture.StartDatabaseAsync();
        }

        output.WriteLine("PostgreSQL started again.");

        // A client that retries as told gets through once the server is back, without an API restart.
        var caseC = await Eventually.ReturnsAsync(
            async _ =>
            {
                using var response = await ResilienceFixture.PostCaseAsync(client, "PT-920204");
                return response.StatusCode == HttpStatusCode.Created ? await ResilienceFixture.CaseIdAsync(response) : Guid.Empty;
            },
            id => id != Guid.Empty,
            TimeSpan.FromSeconds(60),
            "POST /cases succeeds after the restart",
            TimeSpan.FromSeconds(1),
            CancellationToken);

        // The outbox delivers what it held across the restart, and what was written after it.
        await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseB, TimeSpan.FromSeconds(120));
        await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseC, TimeSpan.FromSeconds(60));

        // The event that arrived during the outage is handled once: one completion, one milestone-completed.
        await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(120));
        // Whatever is still in the outbox was already delivered: an envelope sent while PostgreSQL was down could not be
        // deleted afterwards. Relaying it again (Wolverine does at the next start) gives a copy with the same message id,
        // which every consumer's inbox discards. Nothing is in the outbox that did not reach the broker.
        var delivered = await fixture.DrainAllTapsAsync(TimeSpan.FromSeconds(3));
        var left = await fixture.OutboxIdsAsync();
        left.Where(id => !delivered.Contains(id.ToString())).ShouldBeEmpty("every envelope left in the outbox was delivered");
        output.WriteLine($"Outbox after the restart: {left.Count} envelope(s) left, all of them already delivered.");

        var completed = await fixture.ReadAllAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(5));
        completed.Select(tapped => tapped.Message.MessageId).Distinct(StringComparer.Ordinal).Count().ShouldBe(1, "one completion, one event");
        (await fixture.ScalarAsync("select count(*) from milestones where id = @id and status = 'Completed'", ("id", call.MilestoneId))).ShouldBe(1);
        (await fixture.ScalarAsync("select count(*) from wolverine.wolverine_dead_letters")).ShouldBe(0, "nothing was dead-lettered");

        foreach (var caseId in new[] { caseB, caseC })
        {
            var opened = await fixture.ReadAllAsync<CaseOpened>(e => e.CaseId == caseId, TimeSpan.FromSeconds(1));
            opened.Select(tapped => tapped.Message.MessageId).Distinct(StringComparer.Ordinal).Count().ShouldBe(1, $"case-opened of {caseId} has one message id");
        }

        (await fixture.ScalarAsync("select count(*) from cases where patient_ref = 'PT-920203'")).ShouldBe(0, "the request that got 503 saved nothing");
        output.WriteLine($"After the restart: case B's events delivered from the outbox, task-completed {taskCompletedId} handled once, new intakes work. No event lost.");
    }
}
