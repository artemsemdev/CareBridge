using System.Text.Json.Nodes;

namespace Contracts.Tests.Schemas;

/// <summary>The kinds of change that break consumers of an event version.</summary>
internal enum SchemaChangeKind
{
    /// <summary>A property was removed or renamed.</summary>
    PropertyRemoved,

    /// <summary>A new property is required, or an optional property became required.</summary>
    RequiredPropertyAdded,

    /// <summary>A required property became optional, so consumers can no longer rely on it.</summary>
    PropertyNoLongerRequired,

    /// <summary>The JSON type of a value changed, including a change of nullability.</summary>
    TypeChanged,

    /// <summary>The format of a string changed, for example from <c>uuid</c> to free text.</summary>
    FormatChanged,

    /// <summary>An enum value was removed or renamed.</summary>
    EnumValueRemoved,

    /// <summary>An enum value was added. Consumers built against the previous version cannot read it.</summary>
    EnumValueAdded,

    /// <summary>A structural keyword (<c>$ref</c>, <c>items</c>, <c>anyOf</c>, …) changed.</summary>
    StructureChanged,
}

/// <summary>A breaking difference between two schemas of the same event version.</summary>
/// <param name="Kind">The kind of change.</param>
/// <param name="Path">Where the change is, for example <c>$.stops[].sequence</c>.</param>
/// <param name="Description">A readable description of the change.</param>
internal sealed record SchemaChange(SchemaChangeKind Kind, string Path, string Description)
{
    public override string ToString() => $"{Kind} at {Path}: {Description}";
}

/// <summary>
/// Compares the committed schema of an event version with the current one and lists the changes that would break a
/// consumer built against the committed version. Additive changes (a new optional property) are compatible.
/// </summary>
/// <remarks>
/// The rules are deliberately strict and simple, see "Versioning" in
/// <c>docs/architecture/event-contract-policy.md</c>: properties may only be added as optional; existing properties
/// keep their name, type, nullability, format, requiredness and enum values.
/// </remarks>
internal static class SchemaCompatibility
{
    private static readonly string[] StructuralKeywords = ["anyOf", "oneOf", "allOf", "not", "additionalProperties", "prefixItems"];

    public static IReadOnlyList<SchemaChange> FindBreakingChanges(JsonNode baseline, JsonNode current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);

        var changes = new List<SchemaChange>();
        Compare(baseline, current, "$", changes);
        return changes;
    }

    private static void Compare(JsonNode baseline, JsonNode current, string path, List<SchemaChange> changes)
    {
        if (baseline is not JsonObject before || current is not JsonObject after)
        {
            if (!JsonNode.DeepEquals(baseline, current))
            {
                changes.Add(new(SchemaChangeKind.StructureChanged, path, $"schema changed from {baseline.ToJsonString()} to {current.ToJsonString()}"));
            }

            return;
        }

        var beforeRef = (string?)before["$ref"];
        var afterRef = (string?)after["$ref"];
        if (beforeRef is not null || afterRef is not null)
        {
            if (beforeRef != afterRef)
            {
                changes.Add(new(SchemaChangeKind.StructureChanged, path, $"$ref changed from {beforeRef ?? "(none)"} to {afterRef ?? "(none)"}"));
            }

            return;
        }

        CompareTypes(before, after, path, changes);
        CompareFormat(before, after, path, changes);
        CompareEnums(before, after, path, changes);
        CompareProperties(before, after, path, changes);
        CompareRequired(before, after, path, changes);
        CompareItems(before, after, path, changes);

        foreach (var keyword in StructuralKeywords)
        {
            if (!JsonNode.DeepEquals(before[keyword], after[keyword]))
            {
                changes.Add(new(SchemaChangeKind.StructureChanged, path, $"'{keyword}' changed"));
            }
        }
    }

    private static void CompareTypes(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        var beforeTypes = Strings(before["type"]);
        var afterTypes = Strings(after["type"]);
        if (!beforeTypes.SetEquals(afterTypes))
        {
            changes.Add(new(SchemaChangeKind.TypeChanged, path, $"type changed from {Describe(beforeTypes)} to {Describe(afterTypes)}"));
        }
    }

    private static void CompareFormat(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        var beforeFormat = (string?)before["format"];
        var afterFormat = (string?)after["format"];
        if (beforeFormat != afterFormat)
        {
            changes.Add(new(SchemaChangeKind.FormatChanged, path, $"format changed from {beforeFormat ?? "(none)"} to {afterFormat ?? "(none)"}"));
        }
    }

    private static void CompareEnums(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        if (before["enum"] is null && after["enum"] is null)
        {
            return;
        }

        if (before["enum"] is null || after["enum"] is null)
        {
            changes.Add(new(SchemaChangeKind.TypeChanged, path, before["enum"] is null ? "an enum constraint was added" : "the enum constraint was removed"));
            return;
        }

        var beforeValues = EnumValues(before["enum"]);
        var afterValues = EnumValues(after["enum"]);

        foreach (var removed in beforeValues.Except(afterValues).Order(StringComparer.Ordinal))
        {
            changes.Add(new(SchemaChangeKind.EnumValueRemoved, path, $"enum value {removed} was removed or renamed"));
        }

        foreach (var added in afterValues.Except(beforeValues).Order(StringComparer.Ordinal))
        {
            changes.Add(new(SchemaChangeKind.EnumValueAdded, path, $"enum value {added} was added"));
        }
    }

    private static void CompareProperties(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        if (before["properties"] is not JsonObject beforeProperties)
        {
            return;
        }

        var afterProperties = after["properties"] as JsonObject;
        foreach (var (name, beforeSchema) in beforeProperties)
        {
            var propertyPath = $"{path}.{name}";
            if (afterProperties is null || !afterProperties.TryGetPropertyValue(name, out var afterSchema))
            {
                changes.Add(new(SchemaChangeKind.PropertyRemoved, propertyPath, $"property '{name}' was removed or renamed"));
                continue;
            }

            if (beforeSchema is not null && afterSchema is not null)
            {
                Compare(beforeSchema, afterSchema, propertyPath, changes);
            }
        }
    }

    private static void CompareRequired(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        var beforeRequired = Strings(before["required"]);
        var afterRequired = Strings(after["required"]);
        var beforeProperties = before["properties"] as JsonObject;
        var afterProperties = after["properties"] as JsonObject;

        foreach (var name in afterRequired.Except(beforeRequired).Order(StringComparer.Ordinal))
        {
            var existed = beforeProperties?.ContainsKey(name) is true;
            changes.Add(new(
                SchemaChangeKind.RequiredPropertyAdded,
                $"{path}.{name}",
                existed ? $"property '{name}' became required" : $"new required property '{name}'"));
        }

        foreach (var name in beforeRequired.Except(afterRequired).Order(StringComparer.Ordinal))
        {
            // A required property that was removed is already reported as PropertyRemoved.
            if (afterProperties?.ContainsKey(name) is true)
            {
                changes.Add(new(SchemaChangeKind.PropertyNoLongerRequired, $"{path}.{name}", $"property '{name}' is no longer required"));
            }
        }
    }

    private static void CompareItems(JsonObject before, JsonObject after, string path, List<SchemaChange> changes)
    {
        var beforeItems = before["items"];
        var afterItems = after["items"];
        if (beforeItems is null && afterItems is null)
        {
            return;
        }

        if (beforeItems is null || afterItems is null)
        {
            changes.Add(new(SchemaChangeKind.StructureChanged, path, beforeItems is null ? "'items' was added" : "'items' was removed"));
            return;
        }

        Compare(beforeItems, afterItems, $"{path}[]", changes);
    }

    private static HashSet<string> Strings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => [.. array.Select(item => (string?)item).OfType<string>()],
        _ => [(string?)node ?? string.Empty],
    };

    private static HashSet<string> EnumValues(JsonNode? node) =>
        node is JsonArray array
            ? [.. array.Select(item => item?.ToJsonString() ?? "null")]
            : [];

    private static string Describe(HashSet<string> types) =>
        types.Count == 0 ? "(unspecified)" : string.Join(" | ", types.Order(StringComparer.Ordinal));
}
