using System.Xml.Linq;
using Architecture.Tests.Catalog;

namespace Architecture.Tests;

/// <summary>
/// Checks the project layout conventions that the architecture rules rely on: context projects are named
/// <c>&lt;Context&gt;.Domain|Api|Contracts</c> inside <c>src/Contexts/&lt;Context&gt;/</c>, and building blocks are
/// named <c>CareBridge.BuildingBlocks.*</c>.
/// </summary>
public sealed class SolutionLayoutTests
{
    public static TheoryData<string> ContextProjects => [.. RepositoryLayout.ContextProjects().Select(project => project.Path)];

    public static TheoryData<string> ContextFolders =>
    [
        .. RepositoryLayout.ContextProjects()
            .Select(project => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(project.Path)))!)
            .Distinct(StringComparer.Ordinal),
    ];

    public static TheoryData<string> BuildingBlockProjects => [.. RepositoryLayout.BuildingBlockProjects().Select(project => project.Name)];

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

        parsed.ShouldNotBeNull($"{projectName} must end in .Domain, .Api or .Contracts.");
        parsed.Value.Context.ShouldBe(contextFolder, $"{projectName} must live in src/Contexts/{parsed.Value.Context}/.");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ContextFolders))]
    public void Context_HasDomainApiAndContractsProjects(string context)
    {
        var layers = RepositoryLayout.ContextProjects()
            .Select(project => V2Catalog.ParseModuleName(project.Name))
            .Where(parsed => parsed?.Context == context)
            .Select(parsed => parsed!.Value.Layer);

        layers.ShouldBe([ContextLayer.Domain, ContextLayer.Api, ContextLayer.Contracts], ignoreOrder: true);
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
    [MemberData(nameof(BuildingBlockProjects))]
    public void BuildingBlock_IsNamedCareBridgeBuildingBlocks(string projectName)
    {
        projectName.ShouldStartWith("CareBridge.BuildingBlocks.");
    }
}
