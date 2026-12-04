using Architecture.Tests.Catalog;
using Architecture.Tests.Rules;
using ArchUnitNET.Fluent;
using ArchUnitNET.xUnitV3;

namespace Architecture.Tests;

/// <summary>
/// Runs every architecture rule against the real v2 code. The data comes from <see cref="V2Catalog.Repository"/>,
/// which scans src/Contexts, src/BuildingBlocks and src/Bff, so new contexts and blocks are covered automatically.
/// Per-context theories are skipped while no context exists (real contexts arrive in M3).
/// </summary>
public sealed class V2ArchitectureTests
{
    private static V2Catalog Catalog => V2Catalog.Repository;

    public static TheoryData<string> Contexts => [.. Catalog.Contexts];

    public static TheoryData<string> V2Assemblies => [.. Catalog.AllAssemblies.Select(assembly => assembly.GetName().Name!)];

    public static TheoryData<string> BuildingBlocks => [.. Catalog.BuildingBlocks.Select(assembly => assembly.GetName().Name!)];

    public static TheoryData<string> Hosts => [.. Catalog.Hosts.Select(assembly => assembly.GetName().Name!)];

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Domain_DoesNotDependOnInfrastructure(string context) =>
        Check(ArchitectureRules.DomainIsInfrastructureFree(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Domain_DoesNotDependOnApi(string context) =>
        Check(ArchitectureRules.DomainDoesNotDependOnApi(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Context_DoesNotReachIntoOtherContexts(string context) =>
        Check(ArchitectureRules.ContextDoesNotReachIntoOtherContexts(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Contracts_HoldIntegrationEventsOnly(string context) =>
        Check(ArchitectureRules.ContractsArePure(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Migrator_IsNotUsedByOtherProjects(string context) =>
        Check(ArchitectureRules.MigratorIsNotUsedByOtherProjects(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Contexts))]
    public void Context_MakesNoSynchronousCalls(string context) =>
        Check(ArchitectureRules.ContextMakesNoSynchronousCalls(Catalog, context));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(V2Assemblies))]
    public void V2Code_DoesNotDependOnLegacyCode(string assembly) =>
        Check(ArchitectureRules.NoLegacyDependencies(Catalog, Catalog.Assembly(assembly)));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(BuildingBlocks))]
    public void BuildingBlock_DoesNotDependOnContexts(string buildingBlock) =>
        Check(ArchitectureRules.BuildingBlockIsContextAgnostic(Catalog, Catalog.Assembly(buildingBlock)));

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Hosts))]
    public void Host_DoesNotReachIntoContexts(string host) =>
        Check(ArchitectureRules.HostDoesNotReachIntoContexts(Catalog, Catalog.Assembly(host)));

    [Fact]
    public void Hosts_IncludeTheBff()
    {
        // Guards the host rules: if the scan of src/Bff found nothing, they would silently check nothing.
        Catalog.Hosts.Select(assembly => assembly.GetName().Name).ShouldContain(ArchitectureRules.BffAssembly);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(V2Assemblies))]
    public void V2Code_DoesNotCreatePrincipals(string assembly) =>
        Check(ArchitectureRules.NoCodeCreatesAPrincipal(Catalog, Catalog.Assembly(assembly)));

    private static void Check(IArchRule? rule)
    {
        // A null rule means there is nothing to compare against yet, for example only one context exists.
        rule?.Check(Catalog.Architecture);
    }
}
