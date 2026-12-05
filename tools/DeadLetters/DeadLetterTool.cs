using System.Globalization;
using System.Text.Json;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;

namespace CareBridge.DeadLetters;

/// <summary>Runs a <see cref="DeadLetterCommand"/> against a context database (<see cref="DeadLetterAdmin"/>).</summary>
/// <param name="output">Where results go.</param>
/// <param name="error">Where errors go.</param>
/// <param name="environment">Reads an environment variable.</param>
/// <param name="open">Opens the dead letters of a database, given its connection string and Wolverine schema.</param>
internal sealed class DeadLetterTool(
    TextWriter output,
    TextWriter error,
    Func<string, string?> environment,
    Func<string, string, DeadLetterAdmin> open)
{
    /// <summary>The longest exception message <c>list</c> prints, so one dead letter stays one block.</summary>
    public const int ExceptionMessageLength = 300;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Parses and runs a command line.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The exit code: 0 done, 1 failed, 2 wrong usage.</returns>
    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count > 0 && args[0] is "-h" or "--help" or "help")
        {
            await WriteLineAsync(output, DeadLetterCommand.Usage, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        var command = DeadLetterCommand.Parse(args, out var usageError);
        if (command is null)
        {
            await WriteLineAsync(error, $"{usageError}\n\n{DeadLetterCommand.Usage}", cancellationToken).ConfigureAwait(false);
            return 2;
        }

        var connectionString = environment(command.ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            await WriteLineAsync(
                error,
                $"Set {command.ConnectionVariable} to the context database's connection string (the Aspire dashboard shows it on the "
                + "<context>-db resource). It is read from the environment so it never lands in the shell history.",
                cancellationToken).ConfigureAwait(false);
            return 2;
        }

        try
        {
            await using var deadLetters = open(connectionString, command.Schema);
            return command.Verb switch
            {
                DeadLetterVerb.List => await ListAsync(deadLetters, command, cancellationToken).ConfigureAwait(false),
                DeadLetterVerb.Replay => await ReplayAsync(deadLetters, command, cancellationToken).ConfigureAwait(false),
                _ => await PurgeAsync(deadLetters, command, cancellationToken).ConfigureAwait(false),
            };
        }
#pragma warning disable CA1031 // A command-line tool reports any failure as exit code 1, with the reason.
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            // The type and message only: a connection failure's message never contains the password.
            await WriteLineAsync(error, $"Failed: {exception.GetType().Name}: {exception.Message}", cancellationToken).ConfigureAwait(false);
            return 1;
        }
    }

    /// <summary>Formats one dead letter as the <c>list</c> command prints it: metadata only.</summary>
    /// <param name="entry">The dead letter.</param>
    /// <returns>The lines.</returns>
    public static string Format(DeadLetterEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var failedAt = (entry.FailedAt ?? entry.SentAt).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var pending = entry.Replayable ? "  (replay pending)" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"""
            {entry.Id}  failed {failedAt}  {entry.MessageType}  replays: {entry.ReplayCount}{pending}
                subscription: {entry.ReceivedAt}
                source:       {entry.Source}
                exception:    {entry.ExceptionType}: {OneLine(entry.ExceptionMessage)}
            """);
    }

    private static Task WriteLineAsync(TextWriter writer, string text, CancellationToken cancellationToken) =>
        writer.WriteLineAsync(text.AsMemory(), cancellationToken);

    private static string OneLine(string message)
    {
        var line = string.Join(' ', message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length <= ExceptionMessageLength ? line : string.Concat(line.AsSpan(0, ExceptionMessageLength), "…");
    }

    private async Task<int> ListAsync(DeadLetterAdmin deadLetters, DeadLetterCommand command, CancellationToken cancellationToken)
    {
        var page = await deadLetters.ListAsync(command.Filter, command.Limit, cancellationToken).ConfigureAwait(false);
        if (command.Json)
        {
            await WriteLineAsync(output, JsonSerializer.Serialize(page, Json), cancellationToken).ConfigureAwait(false);
            return 0;
        }

        await WriteLineAsync(output, string.Create(
            CultureInfo.InvariantCulture,
            $"{page.TotalCount} dead letter(s){(page.TotalCount > page.Entries.Count ? $", the oldest {page.Entries.Count} shown" : string.Empty)}."), cancellationToken).ConfigureAwait(false);
        foreach (var entry in page.Entries)
        {
            await WriteLineAsync(output, Format(entry), cancellationToken).ConfigureAwait(false);
        }

        return 0;
    }

    private async Task<int> ReplayAsync(DeadLetterAdmin deadLetters, DeadLetterCommand command, CancellationToken cancellationToken)
    {
        var replayed = await deadLetters.ReplayAsync(command.Filter, cancellationToken).ConfigureAwait(false);
        await WriteLineAsync(output, string.Create(
            CultureInfo.InvariantCulture,
            $"Marked {replayed} dead letter(s) for replay. The running context moves them back into its inbox and handles them again; run list to see what failed again."), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    private async Task<int> PurgeAsync(DeadLetterAdmin deadLetters, DeadLetterCommand command, CancellationToken cancellationToken)
    {
        var purged = await deadLetters.PurgeAsync(command.Filter, cancellationToken).ConfigureAwait(false);
        await WriteLineAsync(output, string.Create(CultureInfo.InvariantCulture, $"Purged {purged} dead letter(s)."), cancellationToken).ConfigureAwait(false);
        return 0;
    }
}
