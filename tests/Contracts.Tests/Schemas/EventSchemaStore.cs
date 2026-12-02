using System.Text;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Contracts;

namespace Contracts.Tests.Schemas;

/// <summary>The state of an event's committed schema file compared with the current contract.</summary>
internal enum CommittedSchemaState
{
    /// <summary>The committed file equals the current schema.</summary>
    UpToDate,

    /// <summary>There is no committed file yet: a new event or a new version.</summary>
    Missing,

    /// <summary>The committed file differs from the current schema in a compatible (additive) way.</summary>
    Outdated,

    /// <summary>The current schema breaks consumers of the committed one.</summary>
    Breaking,
}

/// <summary>The result of checking one event against its committed schema.</summary>
internal sealed record SchemaCheck(
    IntegrationEventDescriptor Event,
    CommittedSchemaState State,
    IReadOnlyList<SchemaChange> BreakingChanges);

/// <summary>
/// The committed event schemas: one <c>&lt;type&gt;.v&lt;version&gt;.schema.json</c> file per event version in a
/// folder (<c>contracts/events</c> for the real contracts, a temporary folder in the self-tests).
/// </summary>
/// <param name="directory">The folder that holds the schema files.</param>
internal sealed class EventSchemaStore(string directory)
{
    private const string SchemaFileSuffix = ".schema.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public string Directory { get; } = directory;

    public string PathOf(IntegrationEventDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return Path.Combine(Directory, descriptor.SchemaFileName);
    }

    /// <summary>Compares an event's current schema with its committed file.</summary>
    public SchemaCheck Check(IntegrationEventDescriptor descriptor)
    {
        var path = PathOf(descriptor);
        if (!File.Exists(path))
        {
            return new SchemaCheck(descriptor, CommittedSchemaState.Missing, []);
        }

        var committedText = File.ReadAllText(path);
        var current = EventSchemas.Export(descriptor);
        var committed = JsonNode.Parse(committedText)
            ?? throw new InvalidOperationException($"{path} is empty.");

        var breakingChanges = SchemaCompatibility.FindBreakingChanges(committed, current);
        if (breakingChanges.Count > 0)
        {
            return new SchemaCheck(descriptor, CommittedSchemaState.Breaking, breakingChanges);
        }

        var state = Normalize(committedText) == EventSchemas.ToText(current)
            ? CommittedSchemaState.UpToDate
            : CommittedSchemaState.Outdated;
        return new SchemaCheck(descriptor, state, []);
    }

    /// <summary>
    /// Writes an event's current schema when its file is missing or outdated. A breaking change is never written:
    /// it needs a new version (or a deliberate, reviewed deletion of the committed file).
    /// </summary>
    public SchemaCheck Export(IntegrationEventDescriptor descriptor)
    {
        var check = Check(descriptor);
        if (check.State is CommittedSchemaState.Missing or CommittedSchemaState.Outdated)
        {
            Write(descriptor);
        }

        return check;
    }

    /// <summary>Writes an event's current schema unconditionally. Used to set up self-test baselines.</summary>
    public void Write(IntegrationEventDescriptor descriptor)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathOf(descriptor), EventSchemas.ExportText(descriptor), Utf8NoBom);
    }

    /// <summary>Gets the committed schema files that no current event version produces.</summary>
    public IReadOnlyList<string> FindOrphans(IEnumerable<IntegrationEventDescriptor> events)
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        var expected = events.Select(descriptor => descriptor.SchemaFileName).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. System.IO.Directory.EnumerateFiles(Directory, "*" + SchemaFileSuffix)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => !expected.Contains(name))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
