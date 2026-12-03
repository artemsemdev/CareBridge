namespace CareManagement.Domain.Tests.Support;

/// <summary>Paths in the source tree, found from the test's output directory.</summary>
internal static class RepositoryPaths
{
    private static readonly Lazy<string> LazyRoot = new(FindRoot);

    /// <summary>Gets the repository root: the directory that holds <c>CareBridge.slnx</c>.</summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Gets the folder of the care plan template files.</summary>
    public static string TemplatesFolder =>
        Path.Combine(Root, "src", "Contexts", "CareManagement", "CareManagement.Domain", "Templates");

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
