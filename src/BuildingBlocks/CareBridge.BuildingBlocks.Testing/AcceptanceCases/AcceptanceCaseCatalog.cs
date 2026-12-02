using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit.Sdk;

namespace CareBridge.BuildingBlocks.Testing.AcceptanceCases;

/// <summary>
/// Loads acceptance-case catalogs: the JSON files under <c>tests/AcceptanceCases</c> that hold legacy behaviors as
/// data (test strategy §9, <c>tests/AcceptanceCases/README.md</c>).
/// </summary>
/// <example>
/// <code>
/// public static TheoryData&lt;CatalogCase&lt;ThresholdCase&gt;&gt; Cases =>
///     AcceptanceCaseCatalog.TheoryData&lt;ThresholdCase&gt;("caregap/threshold-evaluator", includeSuperseded: false);
///
/// [Theory]
/// [MemberData(nameof(Cases))]
/// public void Evaluate_MatchesCatalog(CatalogCase&lt;ThresholdCase&gt; testCase)
/// {
///     var c = testCase.Case;
///     ...
/// }
/// </code>
/// </example>
public static class AcceptanceCaseCatalog
{
    /// <summary>The environment variable that overrides the catalog root folder.</summary>
    public const string RootVariable = "CAREBRIDGE_ACCEPTANCE_CASES";

    /// <summary>The catalog folder, relative to the repository root.</summary>
    public const string RelativeRoot = "tests/AcceptanceCases";

    private const string SolutionFileName = "CareBridge.slnx";

    private static readonly ConcurrentDictionary<(Type CaseType, string Name), object> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Gets the catalog root: <see cref="RootVariable"/> if set, else an <c>AcceptanceCases</c> folder next to the
    /// test binaries, else <c>tests/AcceptanceCases</c> in the closest folder above the binaries that holds
    /// <c>CareBridge.slnx</c>.
    /// </summary>
    public static string Root => LazyRoot.Value;

    private static Lazy<string> LazyRoot { get; } = new(FindRoot);

    /// <summary>Loads a catalog. Catalogs are cached per case type and name.</summary>
    /// <typeparam name="TCase">The case type, derived from <see cref="AcceptanceCase"/>.</typeparam>
    /// <param name="name">The catalog name: its path under the root without <c>.json</c>, for example <c>caregap/threshold-evaluator</c>.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="FileNotFoundException">No catalog file has the name.</exception>
    /// <exception cref="InvalidDataException">The file is not a valid catalog.</exception>
    public static AcceptanceCatalog<TCase> Load<TCase>(string name)
        where TCase : AcceptanceCase
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return (AcceptanceCatalog<TCase>)Cache.GetOrAdd((typeof(TCase), name), key => Read<TCase>(key.Name));
    }

    /// <summary>Lists the names of every catalog under <see cref="Root"/>.</summary>
    /// <returns>Catalog names such as <c>audit/audit-event-mapper</c>, sorted.</returns>
    public static IReadOnlyList<string> List() =>
    [
        .. Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith(".schema.json", StringComparison.Ordinal))
            .Select(path => Path.ChangeExtension(Path.GetRelativePath(Root, path), null).Replace('\\', '/'))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Creates xUnit theory data with one row per case. The rows are serializable, so test explorers and
    /// <c>dotnet test --filter</c> show one test per case, named after the case ID and legacy test.
    /// </summary>
    /// <typeparam name="TCase">The case type.</typeparam>
    /// <param name="name">The catalog name.</param>
    /// <param name="includeSuperseded">
    /// Whether to include <see cref="AcceptanceCaseStatus.Superseded"/> cases. Use <see langword="true"/> against legacy
    /// code (it still behaves that way) and <see langword="false"/> against v2 code.
    /// </param>
    /// <returns>The theory data.</returns>
    public static TheoryData<CatalogCase<TCase>> TheoryData<TCase>(string name, bool includeSuperseded = false)
        where TCase : AcceptanceCase =>
    [
        .. Load<TCase>(name).Cases
            .Where(c => includeSuperseded || c.Status == AcceptanceCaseStatus.Active)
            .Select(c => new CatalogCase<TCase>(name, c.Id)),
    ];

    private static AcceptanceCatalog<TCase> Read<TCase>(string name)
        where TCase : AcceptanceCase
    {
        var path = Path.Combine(Root, name.Replace('/', Path.DirectorySeparatorChar) + ".json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Acceptance-case catalog '{name}' not found at {path}. Known catalogs: {string.Join(", ", List())}.", path);
        }

        AcceptanceCatalog<TCase>? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<AcceptanceCatalog<TCase>>(File.ReadAllText(path), Options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Acceptance-case catalog {path} is not valid: {exception.Message}", exception);
        }

        if (catalog is null || catalog.Cases.Count == 0)
        {
            throw new InvalidDataException($"Acceptance-case catalog {path} has no cases.");
        }

        if (catalog.Catalog != name)
        {
            throw new InvalidDataException($"Acceptance-case catalog {path} declares the name '{catalog.Catalog}', expected '{name}'.");
        }

        var duplicates = catalog.Cases.GroupBy(c => c.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0 || catalog.Cases.Any(c => string.IsNullOrWhiteSpace(c.Id)))
        {
            throw new InvalidDataException(
                $"Acceptance-case catalog {path} has blank or duplicate case IDs: {string.Join(", ", duplicates)}.");
        }

        return catalog;
    }

    private static string FindRoot()
    {
        if (Environment.GetEnvironmentVariable(RootVariable) is { Length: > 0 } configured)
        {
            return Path.GetFullPath(configured);
        }

        var nextToBinaries = Path.Combine(AppContext.BaseDirectory, "AcceptanceCases");
        if (Directory.Exists(nextToBinaries))
        {
            return nextToBinaries;
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return Path.Combine(directory.FullName, RelativeRoot.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find {RelativeRoot}: no {SolutionFileName} above {AppContext.BaseDirectory}. Set {RootVariable}.");
    }
}

/// <summary>
/// A theory-data row that refers to one case of a catalog by name and ID. xUnit serializes only the two strings, so
/// every case is discovered as its own test; <see cref="Case"/> loads the case from the cached catalog.
/// </summary>
/// <typeparam name="TCase">The case type.</typeparam>
public sealed class CatalogCase<TCase> : IXunitSerializable
    where TCase : AcceptanceCase
{
    /// <summary>Initializes a new instance of the <see cref="CatalogCase{TCase}"/> class. Used by xUnit deserialization.</summary>
    [Obsolete("Called by the xUnit serializer only.")]
    public CatalogCase()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CatalogCase{TCase}"/> class.</summary>
    /// <param name="catalog">The catalog name.</param>
    /// <param name="id">The case ID.</param>
    public CatalogCase(string catalog, string id)
    {
        CatalogName = catalog;
        Id = id;
    }

    /// <summary>Gets the catalog name.</summary>
    public string CatalogName { get; private set; } = string.Empty;

    /// <summary>Gets the case ID.</summary>
    public string Id { get; private set; } = string.Empty;

    /// <summary>Gets the case.</summary>
    public TCase Case => AcceptanceCaseCatalog.Load<TCase>(CatalogName)[Id];

    /// <inheritdoc />
    public void Deserialize(IXunitSerializationInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        CatalogName = info.GetValue<string>(nameof(CatalogName)) ?? string.Empty;
        Id = info.GetValue<string>(nameof(Id)) ?? string.Empty;
    }

    /// <inheritdoc />
    public void Serialize(IXunitSerializationInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        info.AddValue(nameof(CatalogName), CatalogName);
        info.AddValue(nameof(Id), Id);
    }

    /// <inheritdoc />
    public override string ToString() => Case.ToString();
}
