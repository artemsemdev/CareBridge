namespace Contracts.Tests.Catalog;

/// <summary>
/// Finds the contract projects and the committed schema folder by scanning the repository, so a new context under
/// <c>src/Contexts</c> is checked without editing any test.
/// </summary>
internal static class ContractsLayout
{
    private const string SolutionFileName = "CareBridge.slnx";

    private static readonly Lazy<string> LazyRoot = new(FindRoot);

    /// <summary>Gets the repository root: the closest folder above the test binaries that holds the solution file.</summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Gets the folder of the committed event schemas: <c>contracts/events</c>.</summary>
    public static string EventSchemasDirectory => Path.Combine(Root, "contracts", "events");

    /// <summary>
    /// Gets the names of every <c>*.Contracts</c> project under <c>src/Contexts</c> and <c>src/BuildingBlocks</c>.
    /// By convention the project name is also the assembly name.
    /// </summary>
    public static IReadOnlyList<string> ContractsProjectNames() =>
    [
        .. FindContractsProjects(Path.Combine(Root, "src", "Contexts"))
            .Concat(FindContractsProjects(Path.Combine(Root, "src", "BuildingBlocks")))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static IEnumerable<string> FindContractsProjects(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true };

        return Directory.EnumerateFiles(folder, "*.Contracts.csproj", options)
            .Where(path => !IsBuildOutput(folder, path))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>();
    }

    private static bool IsBuildOutput(string folder, string path) =>
        Path.GetRelativePath(folder, path)
            .Split(Path.DirectorySeparatorChar)
            .Any(segment => segment is "bin" or "obj");

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"Could not find {SolutionFileName} above {AppContext.BaseDirectory}. Run the tests from the repository.");
    }
}
