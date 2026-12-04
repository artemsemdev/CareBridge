namespace Architecture.Tests.Catalog;

/// <summary>
/// Finds the projects that the architecture rules apply to by scanning the repository, so a new context under
/// <c>src/Contexts</c> or a new block under <c>src/BuildingBlocks</c> is checked without editing any test.
/// </summary>
internal static class RepositoryLayout
{
    /// <summary>The solution file at the repository root.</summary>
    public const string SolutionFileName = "CareBridge.slnx";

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
    /// <c>src/Bff/&lt;Project&gt;/&lt;Project&gt;.csproj</c>, and the v2 tools, <c>tools/&lt;Tool&gt;/&lt;Project&gt;.csproj</c>
    /// (the device simulator, #73).
    /// </summary>
    public static IReadOnlyList<ProjectFile> HostProjects() =>
    [
        .. FindProjects(Path.Combine(Root, "src", "Bff"), depth: 1)
            .Concat(FindProjects(Path.Combine(Root, "tools"), depth: 1)),
    ];

    /// <summary>
    /// Gets the names of every project in the repository, at any depth. Build output, package and hidden folders
    /// (<c>bin</c>, <c>obj</c>, <c>node_modules</c>, <c>artifacts</c>, <c>.git</c>, <c>.claude</c> with its worktrees, ...)
    /// are not searched.
    /// </summary>
    public static IReadOnlyList<string> AllProjectNames() =>
    [
        .. AllProjectFiles("*.csproj")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Gets the paths, relative to the root and with forward slashes, of every file matching <paramref name="pattern"/>
    /// (<c>*.csproj</c>, <c>package.json</c>), skipping the same folders as <see cref="AllProjectNames"/>.
    /// </summary>
    /// <param name="pattern">The file name pattern.</param>
    /// <returns>The relative paths, sorted.</returns>
    public static IReadOnlyList<string> AllProjectFiles(string pattern)
    {
        var files = new SortedSet<string>(StringComparer.Ordinal);
        var folders = new Stack<string>([Root]);
        while (folders.TryPop(out var folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder, pattern))
            {
                files.Add(Path.GetRelativePath(Root, file).Replace(Path.DirectorySeparatorChar, '/'));
            }

            foreach (var child in Directory.EnumerateDirectories(folder))
            {
                if (Path.GetFileName(child) is not ("bin" or "obj" or "node_modules" or "artifacts") && !Path.GetFileName(child).StartsWith('.'))
                {
                    folders.Push(child);
                }
            }
        }

        return [.. files];
    }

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
