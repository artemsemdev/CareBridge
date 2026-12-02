using System.Text.Json;
using System.Text.Json.Serialization;

namespace CareBridge.BuildingBlocks.Testing.AcceptanceCases;

/// <summary>Whether a case still describes required behavior.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AcceptanceCaseStatus>))]
public enum AcceptanceCaseStatus
{
    /// <summary>The behavior is required: the v2 implementation must pass the case.</summary>
    Active,

    /// <summary>
    /// The behavior is replaced by a different v2 rule (see <see cref="AcceptanceCase.SupersededReason"/>). The legacy
    /// code still behaves this way, so the case keeps running against it, but v2 tests skip it.
    /// </summary>
    Superseded,
}

/// <summary>
/// One case of an acceptance-case catalog: a behavior ported from a legacy test as data (test strategy §9).
/// Derive from it to add the typed <c>given</c>, <c>when</c> and <c>then</c> sections of a catalog; properties that a
/// derived type does not declare are kept in <see cref="Extra"/>.
/// </summary>
public class AcceptanceCase
{
    /// <summary>Gets or sets the stable case ID, for example <c>TE-03</c>. Never reuse or renumber an ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the legacy test method the case came from.</summary>
    public string LegacyTest { get; set; } = string.Empty;

    /// <summary>Gets or sets the behavior, in one sentence.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the case is still required.</summary>
    public AcceptanceCaseStatus Status { get; set; } = AcceptanceCaseStatus.Active;

    /// <summary>Gets or sets why a superseded case no longer applies to v2, and what replaces it.</summary>
    public string? SupersededReason { get; set; }

    /// <summary>Gets or sets notes for the v2 implementer, such as how the case maps to v2 types.</summary>
    public string? Notes { get; set; }

    /// <summary>Gets or sets the sections that the case type does not declare, such as <c>given</c> and <c>then</c>.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{Id} {LegacyTest}";
}

/// <summary>A catalog file: metadata and the list of cases.</summary>
/// <typeparam name="TCase">The case type.</typeparam>
public sealed class AcceptanceCatalog<TCase>
    where TCase : AcceptanceCase
{
    /// <summary>Gets or sets the catalog name, which is also its path under <c>tests/AcceptanceCases</c>.</summary>
    public string Catalog { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets what the catalog covers and how its cases are read.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the legacy test file the cases were ported from, relative to the repository root.</summary>
    public string LegacySource { get; set; } = string.Empty;

    /// <summary>Gets or sets the v2 issues and test projects that consume the catalog.</summary>
    public IReadOnlyList<string> ConsumedBy { get; set; } = [];

    /// <summary>Gets or sets the cases, in catalog order.</summary>
    public IReadOnlyList<TCase> Cases { get; set; } = [];

    /// <summary>Finds a case by its ID.</summary>
    /// <param name="id">The case ID.</param>
    /// <returns>The case.</returns>
    /// <exception cref="KeyNotFoundException">No case has the ID.</exception>
    public TCase this[string id] =>
        Cases.FirstOrDefault(c => c.Id == id)
        ?? throw new KeyNotFoundException($"Catalog '{Catalog}' has no case '{id}'.");
}
