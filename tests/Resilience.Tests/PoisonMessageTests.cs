using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareBridge.DeadLetters;
using CareManagement.Contracts;
using Coordination.Contracts;
using Resilience.Tests.Infrastructure;

namespace Resilience.Tests;

/// <summary>
/// Scenario 4 (#92): a message the handler cannot process. It is tried three times, then dead-lettered, and the
/// subscription keeps flowing past it. The operator lists it with the dead-letter tool (metadata only, never the
/// payload), fixes the cause, replays it, and it is handled once; a message that can never succeed is purged.
/// </summary>
[Collection(ResilienceTestGroup.Name)]
public sealed class PoisonMessageTests(ResilienceFixture fixture, ITestOutputHelper output)
{
    private const string Call = "follow-up-call-48h";
    private const string Cardiology = "cardiology-follow-up";
    private const string Fault = "resilience_poison_fault";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task PoisonMessage_IsDeadLetteredAfterRetries_DoesNotBlockTheSubscription_AndIsReplayedOnceAfterTheFix()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        using var created = await ResilienceFixture.PostCaseAsync(client, "PT-920401");
        var caseId = await ResilienceFixture.CaseIdAsync(created);
        var milestones = (await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId)).Event.Milestones;
        var call = milestones.Single(m => m.MilestoneCode == Call);
        var cardiology = milestones.Single(m => m.MilestoneCode == Cardiology);

        // A fault only this milestone hits: every attempt to save it fails, as a bug or bad data would make it.
        await fixture.ExecuteAsync($"""
            create or replace function {Fault}() returns trigger language plpgsql as $$
            begin raise exception 'synthetic fault injected by the resilience tests'; end $$;
            create trigger {Fault} before update on milestones for each row
            when (old.id = '{call.MilestoneId}') execute function {Fault}();
            """);

        var taskId = Guid.CreateVersion7();
        Guid poison;
        try
        {
            poison = await fixture.SendAsync(new TaskCompleted(taskId, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId));
            await Eventually.UntilAsync(
                async _ => await DeadLettersAsync(poison) == 1,
                TimeSpan.FromSeconds(60),
                "the poison message is dead-lettered after its retries",
                cancellationToken: CancellationToken);
            output.WriteLine($"task-completed {poison} dead-lettered after {1 + ResilienceFixture.RetryDelays.Length} attempts.");

            // The subscription is not blocked: the next message is handled while the poison one waits.
            await fixture.SendAsync(new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: cardiology.MilestoneId));
            await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == cardiology.MilestoneId);
            output.WriteLine("The next task-completed on the subscription was handled meanwhile.");

            // The operator lists the dead letters: metadata, never the payload.
            var (listed, list) = await RunToolAsync("list");
            output.WriteLine(list);
            listed.ShouldBe(0, list);
            list.ShouldContain(poison.ToString());
            list.ShouldContain("task-completed");
            list.ShouldContain(ResilienceFixture.ContextSubscription);
            list.ShouldMatch(@"exception:\s+\S*(DbUpdateException|PostgresException)", "the exception that made it fail");
            list.ShouldNotContain(caseId.ToString(), customMessage: "the payload never leaves the database");
            list.ShouldNotContain(taskId.ToString(), customMessage: "the payload never leaves the database");
        }
        finally
        {
            // The fix ships.
            await fixture.ExecuteAsync($"drop trigger if exists {Fault} on milestones; drop function if exists {Fault}();");
        }

        (await fixture.ScalarAsync("select count(*) from milestones where id = @id and status = 'Completed'", ("id", call.MilestoneId))).ShouldBe(0);

        var (replayed, replay) = await RunToolAsync("replay", "--id", poison.ToString());
        replayed.ShouldBe(0, replay);
        replay.ShouldContain("Marked 1 dead letter(s) for replay");

        // The running API takes it back into its inbox and handles it, once.
        var (_, completed) = await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(60));
        completed.TaskId.ShouldBe(taskId);
        await Eventually.UntilAsync(async _ => await DeadLettersAsync(poison) == 0, TimeSpan.FromSeconds(30), "the replayed dead letter is gone", cancellationToken: CancellationToken);
        (await fixture.ReadAllAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(5)))
            .Select(tapped => tapped.Message.MessageId).Distinct(StringComparer.Ordinal).Count().ShouldBe(1, "handled once after the replay");
        (await fixture.ScalarAsync("select count(*) from milestones where id = @id and status = 'Completed'", ("id", call.MilestoneId))).ShouldBe(1);

        var (_, after) = await RunToolAsync("list", "--id", poison.ToString());
        after.ShouldContain("0 dead letter(s)");
        output.WriteLine($"Replayed with the tool: task-completed {poison} handled once, milestone completed, dead letters empty.");
    }

    [IntegrationFact]
    public async Task MessageThatCanNeverSucceed_IsDeadLetteredAtOnce_AndPurged()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        using var created = await ResilienceFixture.PostCaseAsync(client, "PT-920402");
        var caseId = await ResilienceFixture.CaseIdAsync(created);
        var call = (await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId)).Event.Milestones.Single(m => m.MilestoneCode == Call);

        // No task id: invalid for good (NonTransientMessageException), so no retries.
        var invalid = await fixture.SendAsync(new TaskCompleted(Guid.Empty, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId));
        await Eventually.UntilAsync(
            async _ => await DeadLettersAsync(invalid) == 1,
            TimeSpan.FromSeconds(60),
            "the invalid message is dead-lettered",
            cancellationToken: CancellationToken);

        var (listed, json) = await RunToolAsync("list", "--id", invalid.ToString(), "--json");
        listed.ShouldBe(0, json);
        json.ShouldContain(nameof(NonTransientMessageException));
        json.ShouldNotContain(caseId.ToString());

        var (refused, refusal) = await RunToolAsync("purge", "--id", invalid.ToString());
        refused.ShouldBe(2, "purge needs --yes");
        refusal.ShouldContain("--yes");
        (await DeadLettersAsync(invalid)).ShouldBe(1);

        var (purged, purge) = await RunToolAsync("purge", "--id", invalid.ToString(), "--yes");
        purged.ShouldBe(0, purge);
        purge.ShouldContain("Purged 1 dead letter(s)");
        (await DeadLettersAsync(invalid)).ShouldBe(0);
        (await fixture.ScalarAsync("select count(*) from milestones where id = @id and status = 'Completed'", ("id", call.MilestoneId))).ShouldBe(0, "a purged message is not handled");
    }

    private Task<long> DeadLettersAsync(Guid messageId) =>
        fixture.ScalarAsync("select count(*) from wolverine.wolverine_dead_letters where id = @id", ("id", messageId));

    /// <summary>Runs the dead-letter tool as an operator would, with the connection string in its environment variable.</summary>
    private async Task<(int ExitCode, string Output)> RunToolAsync(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var connectionString = fixture.DirectConnectionString;
        var tool = new DeadLetterTool(
            stdout,
            stderr,
            name => name == DeadLetterCommand.DefaultConnectionVariable ? connectionString : null,
            (database, schema) => DeadLetterAdmin.Open(database, () => throw new InvalidOperationException("The test database has a password."), schema));
        var exitCode = await tool.RunAsync(args, CancellationToken);
        return (exitCode, stdout.ToString() + stderr);
    }
}
