using System.Reflection;
using ArchUnitNET.Loader;
using ArchModel = ArchUnitNET.Domain.Architecture;

namespace Architecture.Tests.Catalog;

/// <summary>The kinds of project a bounded context consists of.</summary>
internal enum ContextLayer
{
    /// <summary>The pure domain model. Required.</summary>
    Domain,

    /// <summary>The host: features, persistence (DbContext and migrations), messaging and telemetry. Required.</summary>
    Api,

    /// <summary>The integration events, the only project other contexts may use. Required.</summary>
    Contracts,

    /// <summary>
    /// The migration worker that the AppHost runs before the Api. Optional; it may use its own Api, and nothing may use it.
    /// </summary>
    Migrator,
}

/// <summary>One project of a bounded context, loaded as an assembly.</summary>
internal sealed record ContextModule(string Context, ContextLayer Layer, Assembly Assembly)
{
    public string Name => Assembly.GetName().Name!;
}

/// <summary>
/// The set of assemblies the rules check: the context modules, the building blocks, and the legacy namespaces
/// that v2 code must not use. <see cref="Repository"/> is built from the real repository layout; the rule
/// self-tests build their own catalog from the fixture assemblies.
/// </summary>
internal sealed class V2Catalog
{
    private static readonly Lazy<V2Catalog> LazyRepository = new(BuildFromRepository);

    private readonly Lazy<ArchModel> _architecture;

    public V2Catalog(
        IEnumerable<ContextModule> modules,
        IEnumerable<Assembly> buildingBlocks,
        IEnumerable<string> legacyNamespaces,
        IEnumerable<Assembly>? hosts = null)
    {
        Modules = [.. modules];
        BuildingBlocks = [.. buildingBlocks];
        LegacyNamespaces = [.. legacyNamespaces];
        Hosts = [.. hosts ?? []];
        _architecture = new Lazy<ArchModel>(() =>
            new ArchLoader().LoadAssemblies([.. AllAssemblies]).Build());
    }

    /// <summary>Gets the catalog of the real v2 code in this repository.</summary>
    public static V2Catalog Repository => LazyRepository.Value;

    public IReadOnlyList<ContextModule> Modules { get; }

    public IReadOnlyList<Assembly> BuildingBlocks { get; }

    public IReadOnlyList<string> LegacyNamespaces { get; }

    /// <summary>
    /// Gets the v2 hosts that belong to no context: the BFF and its migrator (src/Bff). They may use the building
    /// blocks and ServiceDefaults, never a context's internals.
    /// </summary>
    public IReadOnlyList<Assembly> Hosts { get; }

    public IEnumerable<string> Contexts => Modules.Select(module => module.Context).Distinct(StringComparer.Ordinal);

    public IEnumerable<Assembly> AllAssemblies => Modules.Select(module => module.Assembly).Concat(BuildingBlocks).Concat(Hosts);

    /// <summary>Gets the ArchUnitNET model of <see cref="AllAssemblies"/>, loaded once per catalog.</summary>
    public ArchModel Architecture => _architecture.Value;

    public IEnumerable<ContextModule> ModulesOf(string context) =>
        Modules.Where(module => module.Context == context);

    public ContextModule? Find(string context, ContextLayer layer) =>
        Modules.SingleOrDefault(module => module.Context == context && module.Layer == layer);

    public Assembly Assembly(string name) =>
        AllAssemblies.SingleOrDefault(assembly => assembly.GetName().Name == name)
        ?? throw new ArgumentException($"Assembly {name} is not part of the catalog.", nameof(name));

    /// <summary>
    /// Splits a project name such as <c>CareManagement.Domain</c> into its context and layer.
    /// Returns <see langword="null"/> when the name does not end in a known layer.
    /// </summary>
    public static (string Context, ContextLayer Layer)? ParseModuleName(string projectName)
    {
        ArgumentNullException.ThrowIfNull(projectName);

        var separator = projectName.LastIndexOf('.');
        if (separator <= 0)
        {
            return null;
        }

        return Enum.TryParse<ContextLayer>(projectName[(separator + 1)..], ignoreCase: false, out var layer)
            && Enum.IsDefined(layer)
            ? (projectName[..separator], layer)
            : null;
    }

    private static V2Catalog BuildFromRepository()
    {
        var modules = new List<ContextModule>();
        foreach (var project in RepositoryLayout.ContextProjects())
        {
            var parsed = ParseModuleName(project.Name)
                ?? throw new InvalidOperationException(
                    $"{project.Path} does not follow the <Context>.Domain|Api|Contracts|Migrator naming convention.");
            modules.Add(new ContextModule(parsed.Context, parsed.Layer, Load(project)));
        }

        var buildingBlocks = RepositoryLayout.BuildingBlockProjects().Select(Load);
        var hosts = RepositoryLayout.HostProjects().Select(Load);

        return new V2Catalog(modules, buildingBlocks, RepositoryLayout.LegacyProjectNames(), hosts);
    }

    private static Assembly Load(ProjectFile project)
    {
        try
        {
            return System.Reflection.Assembly.Load(new AssemblyName(project.Name));
        }
        catch (FileNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"{project.Name} ({project.Path}) was not built next to the architecture tests. Check that "
                + "tests/Architecture.Tests still references it through its wildcard and that the project does "
                + "not override AssemblyName.",
                exception);
        }
    }
}
