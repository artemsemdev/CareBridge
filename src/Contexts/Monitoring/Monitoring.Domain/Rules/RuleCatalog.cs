using System.Collections.ObjectModel;
using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Rules;

/// <summary>
/// Every rule definition, loaded from data and validated up front, and the evaluation of new readings against the latest
/// version of every rule:
/// <list type="bullet">
/// <item>a <b>threshold rule</b> per observation type grades each reading on its own (<see cref="ThresholdRule"/>);</item>
/// <item>a <b>trend rule</b> follows a case's readings of one type over a window (<see cref="TrendRule"/>).</item>
/// </list>
/// Loading fails with a <see cref="RuleCatalogException"/> that lists every problem when a definition file is broken,
/// two files define the same version, or two threshold rules cover the same observation type. Load the catalog once at
/// startup and share it; it is immutable.
/// </summary>
/// <remarks>
/// The definitions are versioned files (<c>Rules/Definitions/&lt;id&gt;.v&lt;version&gt;.json</c>), like the care plan
/// templates: changing a threshold is adding a version, reviewed like code, and every hit names the version that
/// produced it. Thresholds are deliberately not overridable through configuration (see the context's README).
/// </remarks>
public sealed class RuleCatalog
{
    /// <summary>The prefix of the embedded definition resources; the rest of the name is the file name.</summary>
    public const string ResourcePrefix = "Monitoring.Domain.Rules.Definitions.";

    private RuleCatalog(IReadOnlyList<RuleDefinition> definitions, IReadOnlyList<RuleDefinition> latest)
    {
        Versions = new ReadOnlyCollection<RuleReference>([.. definitions.Select(definition => definition.Reference)]);
        ThresholdRules = new ReadOnlyCollection<ThresholdRule>([.. latest.Select(definition => definition.Threshold).OfType<ThresholdRule>()]);
        TrendRules = new ReadOnlyCollection<TrendRule>([.. latest.Select(definition => definition.Trend).OfType<TrendRule>()]);
    }

    /// <summary>Gets every rule version, ordered by id, then version.</summary>
    public IReadOnlyList<RuleReference> Versions { get; }

    /// <summary>Gets the latest version of each threshold rule, ordered by id: at most one per observation type.</summary>
    public IReadOnlyList<ThresholdRule> ThresholdRules { get; }

    /// <summary>Gets the latest version of each trend rule, ordered by id.</summary>
    public IReadOnlyList<TrendRule> TrendRules { get; }

    /// <summary>Loads the definitions compiled into this assembly: every <c>Rules/Definitions/*.json</c> file of the project.</summary>
    /// <returns>The catalog.</returns>
    /// <exception cref="RuleCatalogException">A definition is broken or the set of definitions is inconsistent.</exception>
    public static RuleCatalog LoadEmbedded()
    {
        var assembly = typeof(RuleCatalog).Assembly;
        var sources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                return new RuleSource(name[ResourcePrefix.Length..], reader.ReadToEnd());
            })
            .ToList();
        return Load(sources);
    }

    /// <summary>Loads definitions from the given files, for example in tests or from another store.</summary>
    /// <param name="sources">The definition files.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="RuleCatalogException">A definition is broken or the set of definitions is inconsistent.</exception>
    public static RuleCatalog Load(IEnumerable<RuleSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var errors = new List<string>();
        var definitions = new List<RuleDefinition>();
        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source, nameof(sources));
            if (RuleDefinitionParser.Parse(source, errors) is { } definition)
            {
                definitions.Add(definition);
            }
        }

        foreach (var duplicate in definitions.GroupBy(definition => definition.Reference).Where(group => group.Count() > 1))
        {
            errors.Add($"Rule {duplicate.Key} is defined {duplicate.Count()} times; each version is one file.");
        }

        var latest = definitions
            .GroupBy(definition => definition.Reference.Id, StringComparer.Ordinal)
            .Select(group => group.MaxBy(definition => definition.Reference.Version)!)
            .OrderBy(definition => definition.Reference.Id, StringComparer.Ordinal)
            .ToList();

        var thresholdsByType = latest.Select(definition => definition.Threshold).OfType<ThresholdRule>().GroupBy(rule => rule.ObservationType);
        foreach (var claim in thresholdsByType.Where(group => group.Count() > 1))
        {
            errors.Add(
                $"The observation type {claim.Key.Code} has more than one threshold rule: {string.Join(", ", claim.Select(rule => rule.Reference))}. "
                + "Each type has one threshold rule with all its bands.");
        }

        if (errors.Count > 0)
        {
            throw new RuleCatalogException(errors.AsReadOnly());
        }

        var ordered = definitions
            .OrderBy(definition => definition.Reference.Id, StringComparer.Ordinal)
            .ThenBy(definition => definition.Reference.Version)
            .ToList();
        return new RuleCatalog(ordered, latest);
    }

    /// <summary>Finds the threshold rule of an observation type.</summary>
    /// <param name="type">The observation type.</param>
    /// <returns>The latest version of the type's threshold rule, or <see langword="null"/> when the type has none.</returns>
    public ThresholdRule? ThresholdRuleFor(ObservationType type) => ThresholdRules.FirstOrDefault(rule => rule.ObservationType == type);

    /// <summary>Finds the trend rules that follow an observation type.</summary>
    /// <param name="type">The observation type.</param>
    /// <returns>The latest version of each such trend rule.</returns>
    public IReadOnlyList<TrendRule> TrendRulesFor(ObservationType type) => [.. TrendRules.Where(rule => rule.ObservationType == type)];

    /// <summary>
    /// Gets the stored readings that <see cref="Evaluate"/> needs besides the new ones: the windows of every trend rule
    /// around the new readings of its type.
    /// </summary>
    /// <param name="recorded">The new readings.</param>
    /// <returns>The windows to load, one per trend rule and case.</returns>
    public IReadOnlyList<HistoryWindow> HistoryNeeded(IReadOnlyCollection<Observation> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        return [.. TrendRules.SelectMany(rule => rule.HistoryNeeded(recorded))];
    }

    /// <summary>
    /// Evaluates new readings against the latest version of every rule: each reading against its type's threshold rule,
    /// and the readings of every trend rule's type against their cases' history.
    /// </summary>
    /// <param name="recorded">The new readings, of any types and cases.</param>
    /// <param name="history">The stored readings of <see cref="HistoryNeeded"/>; it may include the new readings.</param>
    /// <param name="now">When the rules are evaluated.</param>
    /// <returns>The hits: the threshold hits in the order of the readings' effective times, then the trend hits.</returns>
    public IReadOnlyList<RuleHit> Evaluate(IReadOnlyCollection<Observation> recorded, IReadOnlyCollection<Observation> history, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        ArgumentNullException.ThrowIfNull(history);

        var hits = new List<RuleHit>();
        foreach (var observation in recorded.OrderBy(observation => observation.EffectiveAt).ThenBy(observation => observation.Id))
        {
            if (ThresholdRuleFor(observation.Type)?.Evaluate(observation, now) is { } hit)
            {
                hits.Add(hit);
            }
        }

        foreach (var rule in TrendRules)
        {
            hits.AddRange(rule.Evaluate(recorded, history, now));
        }

        return hits;
    }
}
