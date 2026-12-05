using System.Xml.Linq;
using Architecture.Tests.Catalog;

namespace Architecture.Tests;

/// <summary>
/// Checks the project layout conventions that the architecture rules rely on: the solution holds v2 projects only and no
/// deleted v0.6 project comes back, context projects are named <c>&lt;Context&gt;.Domain|Api|Contracts|Migrator</c> inside
/// <c>src/Contexts/&lt;Context&gt;/</c>, no project references a Migrator, every Api references the security building
/// block, building blocks are named <c>CareBridge.BuildingBlocks.*</c>, and the BFF's projects (src/Bff) reference only
/// building blocks and ServiceDefaults.
/// </summary>
public sealed class SolutionLayoutTests
{
    private static readonly string[] HostReferenceFolders = ["BuildingBlocks", "ServiceDefaults", "Bff"];

    /// <summary>
    /// Contexts that do not have all their required projects yet, with the project they were started with and the issues
    /// that add the rest. Most contexts are built domain-first: the Domain project comes first. A context whose events
    /// another context consumes before it is built is contracts-first: its Contracts project comes first, because the
    /// producer owns the contract (docs/architecture/event-contract-policy.md). Every architecture rule still runs against
    /// the projects the context has. The layout test fails as soon as the context is complete, so the entry is removed by
    /// the issue that completes it (docs/developer/solution-structure.md, section 5).
    /// </summary>
    private static readonly Dictionary<string, (ContextLayer StartedWith, string CompletedBy)> ContextsUnderConstruction = new(StringComparer.Ordinal);

    public static TheoryData<string> ContextProjects => [.. RepositoryLayout.ContextProjects().Select(project => project.Path)];

    public static TheoryData<string> ContextFolders =>
    [
        .. RepositoryLayout.ContextProjects()
            .Select(project => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(project.Path)))!)
            .Distinct(StringComparer.Ordinal),
    ];

    public static TheoryData<string> BuildingBlockProjects => [.. RepositoryLayout.BuildingBlockProjects().Select(project => project.Name)];

    public static TheoryData<string> HostProjects => [.. RepositoryLayout.HostProjects().Select(project => project.Path)];

    /// <summary>
    /// The folders the solution's projects live in: the v2 code (ADR-014) and its tests. Anything else in the solution
    /// is not v2 code.
    /// </summary>
    private static readonly string[] V2ProjectFolders =
    [
        "src/AppHost/", "src/Bff/", "src/BuildingBlocks/", "src/Contexts/", "src/ServiceDefaults/", "tests/",
        "tools/DeadLetters/", "tools/DeviceSimulator/", "tools/SyntheticData/",
    ];

    /// <summary>
    /// The folders of the v0.6 code, deleted at the cutovers (rewrite plan §4, ADR-013); the last of it went at the legacy
    /// cutover (#89). None of them may hold a project again.
    /// </summary>
    private static readonly string[] LegacyFolders =
    [
        "src/services/", "src/gateway/", "src/shared/", "src/web/", "tests/unit/", "tools/db-migrator/", "tools/synthetic-data-generator/",
    ];

    /// <summary>
    /// Legacy v0.6 projects that a cutover deleted (rewrite plan §4, ADR-013: every context milestone ends with deletion),
    /// with the issue that deleted them, so none of them can come back under another folder.
    /// </summary>
    private static readonly Dictionary<string, string> CutOverLegacyProjects = new(StringComparer.Ordinal)
    {
        ["CareBridge.CaseService"] = "#68 (care-management cutover)",
        ["CareBridge.CarePlanService"] = "#68 (care-management cutover)",
        ["CareBridge.CaseService.UnitTests"] = "#68 (care-management cutover)",
        ["CareBridge.ObservationService"] = "#76 (monitoring cutover)",
        ["CareBridge.CareGapEngine"] = "#76 (monitoring cutover)",
        ["CareBridge.CareGapEngine.UnitTests"] = "#76 (monitoring cutover)",
        ["CareBridge.TaskService"] = "#83 (coordination cutover)",
        ["CareBridge.AppointmentService"] = "#83 (coordination cutover)",
        ["CareBridge.NotificationService"] = "#83 (coordination cutover)",
        ["CareBridge.TaskService.UnitTests"] = "#83 (coordination cutover)",
        ["CareBridge.AppointmentService.UnitTests"] = "#83 (coordination cutover)",
        ["CareBridge.DbMigrator"] = "#83 (coordination cutover: it migrated only the task, appointment and notification databases)",
        ["CareBridge.AuditService"] = "#89 (legacy cutover)",
        ["CareBridge.ReportingService"] = "#89 (legacy cutover)",
        ["CareBridge.Gateway"] = "#89 (legacy cutover)",
        ["CareBridge.Shared.Contracts"] = "#89 (legacy cutover)",
        ["CareBridge.Shared.Infrastructure"] = "#89 (legacy cutover)",
        ["CareBridge.AuditService.UnitTests"] = "#89 (legacy cutover)",
        ["CareBridge.ReportingService.UnitTests"] = "#89 (legacy cutover)",
        ["CareBridge.Contracts.UnitTests"] = "#89 (legacy cutover)",
    };

    public static TheoryData<string> CutOverLegacyProjectNames => [.. CutOverLegacyProjects.Keys];

    public static TheoryData<string> LegacyFolderNames => [.. LegacyFolders];

    [Fact]
    public void Solution_ContainsOnlyV2Projects()
    {
        var outside = SolutionProjectPaths()
            .Where(path => !V2ProjectFolders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal)))
            .ToList();

        outside.ShouldBeEmpty($"Every project in {RepositoryLayout.SolutionFileName} lives in {string.Join(", ", V2ProjectFolders)}.");
    }

    [Theory]
    [MemberData(nameof(LegacyFolderNames))]
    public void ALegacyFolder_HoldsNoProject(string folder)
    {
        // Looks for project files, not for the folder: a checkout that predates #89 may keep ignored build output or
        // node_modules there.
        string[] projects =
        [
            .. RepositoryLayout.AllProjectFiles("*.csproj"),
            .. RepositoryLayout.AllProjectFiles("package.json"),
        ];

        projects.Where(path => path.StartsWith(folder, StringComparison.Ordinal))
            .ShouldBeEmpty($"{folder} held the v0.6 code, deleted at the cutovers (#68, #76, #83, #89).");
        SolutionProjectPaths().Where(path => path.StartsWith(folder, StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(CutOverLegacyProjectNames))]
    public void ACutOverLegacyProject_IsNeitherInTheRepositoryNorInTheSolution(string projectName)
    {
        var deletedBy = CutOverLegacyProjects[projectName];

        RepositoryLayout.AllProjectNames().ShouldNotContain(projectName, $"{projectName} was deleted by {deletedBy}.");
        SolutionProjectPaths().Select(path => Path.GetFileNameWithoutExtension(path))
            .ShouldNotContain(projectName, $"{projectName} was deleted by {deletedBy}.");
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

        if (ContextsUnderConstruction.TryGetValue(context, out var underConstruction))
        {
            underConstruction.StartedWith.ShouldBeOneOf(ContextLayer.Domain, ContextLayer.Contracts);
            required.ShouldContain(underConstruction.StartedWith, $"{context} is built {underConstruction.StartedWith}-first, so that project comes first.");
            required.ToHashSet().SetEquals(complete).ShouldBeFalse(
                $"{context} now has its Domain, Api and Contracts projects; remove it from {nameof(ContextsUnderConstruction)} ({underConstruction.CompletedBy}).");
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
        // The BFF (#49), its migrator and the v2 tools (the device simulator, #73) may use the building blocks and
        // ServiceDefaults, never a context project (ADR-014, ADR-018). This also catches a
        // ProjectReference that uses no type yet.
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

    private static List<string> SolutionProjectPaths() =>
    [
        .. XDocument.Load(Path.Combine(RepositoryLayout.Root, RepositoryLayout.SolutionFileName))
            .Descendants("Project")
            .Select(project => (project.Attribute("Path")?.Value ?? string.Empty).Replace('\\', '/')),
    ];
}
