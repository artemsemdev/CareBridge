using System.Xml.Linq;
using Architecture.Tests.Catalog;

namespace Architecture.Tests;

/// <summary>
/// Checks the project layout conventions that the architecture rules rely on: context projects are named
/// <c>&lt;Context&gt;.Domain|Api|Contracts|Migrator</c> inside <c>src/Contexts/&lt;Context&gt;/</c>, no project references a
/// Migrator, every Api references the security building block, building blocks are named <c>CareBridge.BuildingBlocks.*</c>,
/// and the BFF's projects (src/Bff) reference only building blocks and ServiceDefaults.
/// </summary>
public sealed class SolutionLayoutTests
{
    private static readonly string[] HostReferenceFolders = ["BuildingBlocks", "ServiceDefaults", "Bff"];

    /// <summary>
    /// Contexts that are built domain-first and do not have all their required projects yet, with the issues that add
    /// the rest. Such a context must already have its Domain project; every architecture rule still runs against the
    /// projects it has. The layout test fails as soon as the context is complete, so the entry is removed by the issue
    /// that completes it (docs/developer/solution-structure.md, section 5).
    /// </summary>
    private static readonly Dictionary<string, string> ContextsUnderConstruction = new(StringComparer.Ordinal)
    {
        ["CareManagement"] = "#65 adds CareManagement.Contracts, the only project it still lacks",
    };

    public static TheoryData<string> ContextProjects => [.. RepositoryLayout.ContextProjects().Select(project => project.Path)];

    public static TheoryData<string> ContextFolders =>
    [
        .. RepositoryLayout.ContextProjects()
            .Select(project => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(project.Path)))!)
            .Distinct(StringComparer.Ordinal),
    ];

    public static TheoryData<string> BuildingBlockProjects => [.. RepositoryLayout.BuildingBlockProjects().Select(project => project.Name)];

    public static TheoryData<string> HostProjects => [.. RepositoryLayout.HostProjects().Select(project => project.Path)];

    [Fact]
    public void LegacyProjects_AreFound()
    {
        // Guards the legacy rule: if the scan finds nothing, NoLegacyDependencies would silently check nothing.
        RepositoryLayout.LegacyProjectNames().ShouldContain("CareBridge.Shared.Contracts");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ContextProjects))]
    public void ContextProject_IsNamedAfterItsContextFolderAndLayer(string projectPath)
    {
        var projectName = Path.GetFileNameWithoutExtension(projectPath);
        var contextFolder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(projectPath)));

        var parsed = V2Catalog.ParseModuleName(projectName);

        parsed.ShouldNotBeNull($"{projectName} must end in .Domain, .Api, .Contracts or .Migrator.");
        parsed.Value.Context.ShouldBe(contextFolder, $"{projectName} must live in src/Contexts/{parsed.Value.Context}/.");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ContextFolders))]
    public void Context_HasDomainApiAndContractsProjects(string context)
    {
        var layers = RepositoryLayout.ContextProjects()
            .Select(project => V2Catalog.ParseModuleName(project.Name))
            .Where(parsed => parsed?.Context == context)
            .Select(parsed => parsed!.Value.Layer)
            .ToList();

        // The Migrator is optional: a context without a database of its own needs none.
        var required = layers.Where(layer => layer != ContextLayer.Migrator).ToList();
        ContextLayer[] complete = [ContextLayer.Domain, ContextLayer.Api, ContextLayer.Contracts];

        if (ContextsUnderConstruction.TryGetValue(context, out var completedBy))
        {
            required.ShouldContain(ContextLayer.Domain, $"{context} is built domain-first, so its Domain project comes first.");
            required.ToHashSet().SetEquals(complete).ShouldBeFalse(
                $"{context} now has its Domain, Api and Contracts projects; remove it from {nameof(ContextsUnderConstruction)} ({completedBy}).");
            return;
        }

        required.ShouldBe(complete, ignoreOrder: true);
    }

    [Fact]
    public void ContextsUnderConstruction_AreExistingContexts()
    {
        // A stale entry for a context that was renamed or removed would exempt nothing and hide the mistake.
        var contexts = RepositoryLayout.ContextProjects()
            .Select(project => V2Catalog.ParseModuleName(project.Name)?.Context)
            .ToHashSet(StringComparer.Ordinal);

        ContextsUnderConstruction.Keys.ShouldAllBe(context => contexts.Contains(context));
    }

    [Fact]
    public void MigratorProjects_AreNotReferencedByAnyProjectUnderSrc()
    {
        // ArchUnitNET sees type dependencies only (V2ArchitectureTests.Migrator_IsNotUsedByOtherProjects); this also
        // catches a ProjectReference that uses no type yet. Test projects may reference a Migrator to run it in-process.
        var source = Path.Combine(RepositoryLayout.Root, "src");
        var references =
            from projectPath in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories)
            where !projectPath.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !projectPath.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            from reference in XDocument.Load(projectPath).Descendants("ProjectReference")
            let include = reference.Attribute("Include")?.Value ?? string.Empty
            where Path.GetFileNameWithoutExtension(include.Replace('\\', '/')) is { } name
                && V2Catalog.ParseModuleName(name)?.Layer == ContextLayer.Migrator
            select $"{Path.GetRelativePath(RepositoryLayout.Root, projectPath)} references {include}";

        references.ShouldBeEmpty("A context's Migrator is an entry point; no project under src/ may reference it.");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ContextProjects))]
    public void DomainProject_DoesNotReferenceAspNetCore(string projectPath)
    {
        if (V2Catalog.ParseModuleName(Path.GetFileNameWithoutExtension(projectPath))?.Layer != ContextLayer.Domain)
        {
            return;
        }

        var project = XDocument.Load(projectPath);

        project.Root!.Attribute("Sdk")?.Value.ShouldBe("Microsoft.NET.Sdk");
        project.Descendants("FrameworkReference").ShouldBeEmpty();
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ContextProjects))]
    public void ApiProject_ReferencesTheSecurityBuildingBlock(string projectPath)
    {
        // Every v2 service validates tokens itself and authorizes every endpoint (ADR-018 §3, #50). An Api without the
        // security building block would answer anonymous callers.
        if (V2Catalog.ParseModuleName(Path.GetFileNameWithoutExtension(projectPath))?.Layer != ContextLayer.Api)
        {
            return;
        }

        var references = XDocument.Load(projectPath).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((reference.Attribute("Include")?.Value ?? string.Empty).Replace('\\', '/')));

        references.ShouldContain(
            "CareBridge.BuildingBlocks.Security",
            $"{Path.GetFileName(projectPath)} must reference CareBridge.BuildingBlocks.Security and call AddCareBridgeSecurity() (ADR-018 §3).");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(HostProjects))]
    public void HostProject_ReferencesOnlyBuildingBlocksServiceDefaultsAndItsOwnProjects(string projectPath)
    {
        // The BFF (#49) and its migrator may use the building blocks and ServiceDefaults, never a context project or
        // legacy code (ADR-014, ADR-018). This also catches a ProjectReference that uses no type yet.
        var allowed = HostReferenceFolders
            .Select(folder => Path.Combine(RepositoryLayout.Root, "src", folder) + Path.DirectorySeparatorChar)
            .ToList();
        var projectFolder = Path.GetDirectoryName(projectPath)!;

        var forbidden = XDocument.Load(projectPath).Descendants("ProjectReference")
            .Select(reference => Path.GetFullPath((reference.Attribute("Include")?.Value ?? string.Empty).Replace('\\', Path.DirectorySeparatorChar), projectFolder))
            .Where(reference => !allowed.Any(folder => reference.StartsWith(folder, StringComparison.Ordinal)))
            .Select(reference => Path.GetRelativePath(RepositoryLayout.Root, reference))
            .ToList();

        forbidden.ShouldBeEmpty($"{Path.GetFileName(projectPath)} may reference only src/BuildingBlocks, src/ServiceDefaults and src/Bff.");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(BuildingBlockProjects))]
    public void BuildingBlock_IsNamedCareBridgeBuildingBlocks(string projectName)
    {
        projectName.ShouldStartWith("CareBridge.BuildingBlocks.");
    }
}
