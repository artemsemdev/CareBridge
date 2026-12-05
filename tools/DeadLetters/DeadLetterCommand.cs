using System.Globalization;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;

namespace CareBridge.DeadLetters;

/// <summary>What the tool does.</summary>
internal enum DeadLetterVerb
{
    /// <summary>Lists dead letters, metadata only.</summary>
    List,

    /// <summary>Hands dead letters back to the context's inbox.</summary>
    Replay,

    /// <summary>Deletes dead letters.</summary>
    Purge,
}

/// <summary>A parsed command line.</summary>
/// <param name="Verb">The command.</param>
/// <param name="Filter">Which dead letters.</param>
/// <param name="All">Whether <c>--all</c> was given (replay and purge need it to touch every dead letter).</param>
/// <param name="Limit">The most dead letters to list.</param>
/// <param name="ConnectionVariable">The environment variable with the context database's connection string.</param>
/// <param name="Schema">The schema of Wolverine's tables.</param>
/// <param name="Confirmed">Whether <c>--yes</c> was given (purge needs it).</param>
/// <param name="Json">Whether to list as JSON.</param>
internal sealed record DeadLetterCommand(
    DeadLetterVerb Verb,
    DeadLetterFilter Filter,
    bool All,
    int Limit,
    string ConnectionVariable,
    string Schema,
    bool Confirmed,
    bool Json)
{
    /// <summary>The environment variable the connection string is read from by default.</summary>
    public const string DefaultConnectionVariable = "CAREBRIDGE_DEAD_LETTERS_DB";

    /// <summary>The usage text.</summary>
    public const string Usage = """
        carebridge-dead-letters: inspect, replay and purge a context's dead letters (docs/runbooks/dead-letter-replay.md).

        Usage:
          carebridge-dead-letters list   [--id <guid>]... [--exception <type>] [--message-type <type>] [--limit <n>] [--json]
          carebridge-dead-letters replay (--id <guid>... | --exception <type> | --message-type <type> | --all)
          carebridge-dead-letters purge  (--id <guid>... | --exception <type> | --message-type <type> | --all) --yes

        The context database's connection string is read from an environment variable, never from the command line:
          --connection-env <name>  the variable (default CAREBRIDGE_DEAD_LETTERS_DB)
          --schema <name>          the schema of Wolverine's tables (default wolverine)

        list shows metadata only (id, message type, subscription, exception, times), never a payload.
        replay marks dead letters replayable; the running context moves them back into its inbox within seconds and
        handles them again, for its own subscription only. purge deletes them for good.
        Exit codes: 0 done, 1 failed, 2 wrong usage.
        """;

    /// <summary>Parses the command line.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="error">Why the arguments are wrong, when they are.</param>
    /// <returns>The command, or <see langword="null"/>.</returns>
    public static DeadLetterCommand? Parse(IReadOnlyList<string> args, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        error = null;
        DeadLetterVerb? command = args.Count == 0 ? null : args[0] switch
        {
            "list" => DeadLetterVerb.List,
            "replay" => DeadLetterVerb.Replay,
            "purge" => DeadLetterVerb.Purge,
            _ => null,
        };
        if (command is not { } verb)
        {
            error = args.Count == 0 ? "A command is required: list, replay or purge." : $"Unknown command '{args[0]}'.";
            return null;
        }

        var ids = new List<Guid>();
        string? exceptionType = null;
        string? messageType = null;
        var all = false;
        var limit = 50;
        var variable = DefaultConnectionVariable;
        var schema = "wolverine";
        var confirmed = false;
        var json = false;

        for (var index = 1; index < args.Count; index++)
        {
            var option = args[index];
            string Value()
            {
                if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new FormatException($"{option} needs a value.");
                }

                return args[++index];
            }

            try
            {
                switch (option)
                {
                    case "--id":
                        ids.Add(Guid.TryParse(Value(), out var id) ? id : throw new FormatException("--id takes a message id (a GUID)."));
                        break;
                    case "--exception":
                        exceptionType = Value();
                        break;
                    case "--message-type":
                        messageType = Value();
                        break;
                    case "--all":
                        all = true;
                        break;
                    case "--limit":
                        limit = int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                            ? parsed
                            : throw new FormatException("--limit takes a positive number.");
                        break;
                    case "--connection-env":
                        variable = Value();
                        break;
                    case "--schema":
                        schema = Value();
                        break;
                    case "--yes":
                        confirmed = true;
                        break;
                    case "--json":
                        json = true;
                        break;
                    default:
                        throw new FormatException(option.StartsWith("--", StringComparison.Ordinal)
                            ? $"Unknown option {option}."
                            : $"Unexpected argument '{option}'. A connection string is never passed on the command line; set {DefaultConnectionVariable}.");
                }
            }
            catch (FormatException exception)
            {
                error = exception.Message;
                return null;
            }
        }

        var filter = new DeadLetterFilter(ids, exceptionType, messageType);
        if (verb != DeadLetterVerb.List && filter.IsEmpty && !all)
        {
            error = $"{verb.ToString().ToLowerInvariant()} needs --id, --exception or --message-type, or --all for every dead letter.";
            return null;
        }

        if (all && !filter.IsEmpty)
        {
            error = "--all selects every dead letter; leave out --id, --exception and --message-type.";
            return null;
        }

        if (verb == DeadLetterVerb.Purge && !confirmed)
        {
            error = "purge deletes dead letters for good; add --yes to confirm.";
            return null;
        }

        return new DeadLetterCommand(verb, filter, all, limit, variable, schema, confirmed, json);
    }
}
