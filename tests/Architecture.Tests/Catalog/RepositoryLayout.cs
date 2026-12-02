namespace Architecture.Tests.Catalog;

/// <summary>
/// Finds the projects that the architecture rules apply to by scanning the repository, so a new context under
/// <c>src/Contexts</c> or a new block under <c>src/BuildingBlocks</c> is checked without editing any test.
/// </summary>
internal static class RepositoryLayout
{
    private const string SolutionFileName = "CareBridge.slnx";

    private static readonly Lazy<string> LazyRoot = new(FindRoot);

    /// <summary>Gets the repository root: the closest folder above the test binaries that holds the solution file.</summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Gets the v2 context projects: <c>src/Contexts/&lt;Context&gt;/&lt;Project&gt;/&lt;Project&gt;.csproj</c>.</summary>
    public static IReadOnlyList<ProjectFile> ContextProjects() =>
        FindProjects(Path.Combine(Root, "src", "Contexts"), depth: 2);

    /// <summary>Gets the v2 building block projects: <c>src/BuildingBlocks/&lt;Project&gt;/&lt;Project&gt;.csproj</c>.</summary>
    public static IReadOnlyList<ProjectFile> BuildingBlockProjects() =>
        FindProjects(Path.Combine(Root, "src", "BuildingBlocks"), depth: 1);

    /// <summary>
    /// Gets the v2 host projects outside the contexts: the BFF and its migrator,
    /// <c>src/Bff/&lt;Project&gt;/&lt;Project&gt;.csproj</c>.
    /// </summary>
    public static IReadOnlyList<ProjectFile> HostProjects() =>
        FindProjects(Path.Combine(Root, "src", "Bff"), depth: 1);

    /// <summary>
    /// Gets the names of the v0.6 legacy projects (services, gateway, shared libraries and tools). Their assembly
    /// names are also their root namespaces, so the names double as forbidden namespace prefixes.
    /// </summary>
    public static IReadOnlyList<string> LegacyProjectNames() =>
    [
        .. FindProjects(Path.Combine(Root, "src", "services"), depth: 2)
            .Concat(FindProjects(Path.Combine(Root, "src", "gateway"), depth: 1))
            .Concat(FindProjects(Path.Combine(Root, "src", "shared"), depth: 1))
            .Concat(FindProjects(Path.Combine(Root, "tools"), depth: 2))
            .Select(project => project.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static List<ProjectFile> FindProjects(string folder, int depth)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = depth };

        return
        [
            .. Directory.EnumerateFiles(folder, "*.csproj", options)
                .Where(path => Depth(folder, path) == depth)
                .Select(path => new ProjectFile(Path.GetFileNameWithoutExtension(path), path))
                .OrderBy(project => project.Name, StringComparer.Ordinal),
        ];
    }

    private static int Depth(string folder, string path) =>
        Path.GetRelativePath(folder, Path.GetDirectoryName(path)!)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Length;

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

/// <summary>A project file found in the repository.</summary>
/// <param name="Name">The project name, which by convention is also the assembly name.</param>
/// <param name="Path">The absolute path of the .csproj file.</param>
internal sealed record ProjectFile(string Name, string Path);
