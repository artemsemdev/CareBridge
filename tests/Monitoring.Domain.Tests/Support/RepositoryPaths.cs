namespace Monitoring.Domain.Tests.Support;

/// <summary>Paths in the source tree, found from the test's output directory.</summary>
internal static class RepositoryPaths
{
    private static readonly Lazy<string> LazyRoot = new(FindRoot);

    /// <summary>Gets the repository root: the directory that holds <c>CareBridge.slnx</c>.</summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Gets the folder of the rule definition files.</summary>
    public static string RuleDefinitionsFolder =>
        Path.Combine(Root, "src", "Contexts", "Monitoring", "Monitoring.Domain", "Rules", "Definitions");

    /// <summary>Gets the observation reference page, whose tables document the catalog and the rules.</summary>
    public static string ObservationReferenceDoc => Path.Combine(Root, "docs", "domain", "observation-reference.md");

    /// <summary>Gets the monitoring API's configuration file, which holds the alert lifecycle settings.</summary>
    public static string MonitoringApiAppSettings =>
        Path.Combine(Root, "src", "Contexts", "Monitoring", "Monitoring.Api", "appsettings.json");

    /// <summary>Gets the rule definition files: every JSON file of the folder but the schema.</summary>
    public static IReadOnlyList<string> RuleDefinitionFiles =>
    [
        .. Directory.GetFiles(RuleDefinitionsFolder, "*.json")
            .Where(path => !path.EndsWith(".schema.json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Run the tests from the repository: CareBridge.slnx was not found.");
    }
}
