using CareBridge.BuildingBlocks.Messaging.DeadLetters;
using CareBridge.DeadLetters;

namespace Resilience.Tests;

/// <summary>
/// The dead-letter tool's command line and output (#92), without a database: what it accepts, what it refuses, and
/// that a listed dead letter shows metadata only. <see cref="PoisonMessageTests"/> runs it against a real one.
/// </summary>
public sealed class DeadLetterToolTests
{
    private static readonly Guid Id = Guid.Parse("0196f2a4-5b7c-7d8e-9f01-23456789abcd");

    [Fact]
    public void List_WithoutOptions_ListsEverything_FiftyAtATime()
    {
        var command = DeadLetterCommand.Parse(["list"], out var error).ShouldNotBeNull(error);

        command.Verb.ShouldBe(DeadLetterVerb.List);
        command.Filter.IsEmpty.ShouldBeTrue();
        command.Limit.ShouldBe(50);
        command.ConnectionVariable.ShouldBe(DeadLetterCommand.DefaultConnectionVariable);
        command.Schema.ShouldBe("wolverine");
    }

    [Fact]
    public void Options_AreParsed()
    {
        var command = DeadLetterCommand.Parse(
            ["replay", "--id", Id.ToString(), "--id", Id.ToString(), "--exception", "System.TimeoutException", "--message-type", "x.v1",
                "--connection-env", "CM_DB", "--schema", "wolverine2"],
            out var error).ShouldNotBeNull(error);

        command.Verb.ShouldBe(DeadLetterVerb.Replay);
        command.Filter.Ids.ShouldBe([Id, Id]);
        (command.Filter.ExceptionType, command.Filter.MessageType).ShouldBe(("System.TimeoutException", "x.v1"));
        (command.ConnectionVariable, command.Schema).ShouldBe(("CM_DB", "wolverine2"));
    }

    [Theory]
    [InlineData(new string[0], "A command is required")]
    [InlineData(new[] { "drop" }, "Unknown command 'drop'")]
    [InlineData(new[] { "replay" }, "replay needs --id")]
    [InlineData(new[] { "purge", "--all" }, "add --yes")]
    [InlineData(new[] { "purge", "--all", "--id", "0196f2a4-5b7c-7d8e-9f01-23456789abcd", "--yes" }, "--all selects every dead letter")]
    [InlineData(new[] { "list", "--id", "not-a-guid" }, "--id takes a message id")]
    [InlineData(new[] { "list", "--limit", "0" }, "--limit takes a positive number")]
    [InlineData(new[] { "list", "--exception" }, "--exception needs a value")]
    [InlineData(new[] { "list", "--verbose" }, "Unknown option --verbose")]
    [InlineData(new[] { "list", "Host=db;Password=x" }, "never passed on the command line")]
    public void WrongUsage_IsRefused_WithTheReason(string[] args, string reason)
    {
        DeadLetterCommand.Parse(args, out var error).ShouldBeNull();

        error.ShouldNotBeNull().ShouldContain(reason);
    }

    [Fact]
    public void ReplayAndPurge_OfEverything_NeedAll_AndPurgeNeedsYes()
    {
        DeadLetterCommand.Parse(["replay", "--all"], out _).ShouldNotBeNull().All.ShouldBeTrue();
        DeadLetterCommand.Parse(["purge", "--all", "--yes"], out _).ShouldNotBeNull().Confirmed.ShouldBeTrue();
    }

    [Fact]
    public void Format_ShowsMetadataOnly_OnOneShortLinePerField()
    {
        var entry = new DeadLetterEntry(
            Id,
            "carebridge.coordination.task-completed.v1",
            "asb://topic/carebridge.coordination.task-completed.v1/care-management",
            "/carebridge/coordination",
            "Microsoft.EntityFrameworkCore.DbUpdateException",
            "An error occurred while saving.\nSee the inner exception. " + new string('x', 400),
            new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 5, 9, 0, 2, TimeSpan.Zero),
            ReplayCount: 1,
            Replayable: true);

        var text = DeadLetterTool.Format(entry);

        var lines = text.Split('\n');
        lines.Length.ShouldBe(4);
        lines[0].ShouldBe($"{Id}  failed 2026-12-05 09:00:02Z  carebridge.coordination.task-completed.v1  replays: 1  (replay pending)");
        lines[1].ShouldContain("care-management");
        lines[3].ShouldStartWith("    exception:    Microsoft.EntityFrameworkCore.DbUpdateException: An error occurred while saving. See the inner exception.");
        lines[3].Length.ShouldBeLessThan(DeadLetterTool.ExceptionMessageLength + 100);
    }

    [Fact]
    public async Task Run_WithoutTheConnectionVariable_ExplainsWhereItComesFrom_AndOpensNothing()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var opened = false;
        var tool = new DeadLetterTool(output, error, _ => null, (_, _) =>
        {
            opened = true;
            throw new InvalidOperationException("not reached");
        });

        var exitCode = await tool.RunAsync(["list"], TestContext.Current.CancellationToken);

        exitCode.ShouldBe(2);
        error.ToString().ShouldContain(DeadLetterCommand.DefaultConnectionVariable);
        opened.ShouldBeFalse();
    }

    [Fact]
    public async Task Run_WhenTheDatabaseFails_ReportsTheReason_WithExitCode1()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var tool = new DeadLetterTool(output, error, _ => "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1", (connectionString, schema) =>
            DeadLetterAdmin.Open(connectionString, () => throw new InvalidOperationException("no credential in this test"), schema));

        var exitCode = await tool.RunAsync(["list"], TestContext.Current.CancellationToken);

        exitCode.ShouldBe(1);
        error.ToString().ShouldStartWith("Failed: ");
    }

    [Fact]
    public async Task Help_PrintsTheUsage()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var tool = new DeadLetterTool(output, error, _ => null, (_, _) => throw new InvalidOperationException("not reached"));

        (await tool.RunAsync(["--help"], TestContext.Current.CancellationToken)).ShouldBe(0);

        output.ToString().ShouldContain("carebridge-dead-letters list");
    }
}
