using System.Reflection;
using Architecture.Tests.Catalog;
using Architecture.Tests.Rules;
using ArchUnitNET.Fluent;
using ArchUnitNET.xUnitV3;

namespace Architecture.Tests;

/// <summary>
/// Proves that the rules work: each rule passes for the clean fixture context (ArchFixture.Alpha) and reports
/// the deliberate violations in ArchFixture.Beta and ArchFixture.BuildingBlocks.Leaky
/// (tests/Architecture.Fixtures). Without these tests a rule that matches nothing would pass silently.
/// </summary>
public sealed class RuleSelfTests
{
    private const string CleanContext = "ArchFixture.Alpha";
    private const string ViolatingContext = "ArchFixture.Beta";

    private static readonly Dictionary<string, Func<V2Catalog, string, IArchRule?>> ContextRules = new(StringComparer.Ordinal)
    {
        [nameof(ArchitectureRules.DomainIsInfrastructureFree)] = ArchitectureRules.DomainIsInfrastructureFree,
        [nameof(ArchitectureRules.DomainDoesNotDependOnApi)] = ArchitectureRules.DomainDoesNotDependOnApi,
        [nameof(ArchitectureRules.ContextDoesNotReachIntoOtherContexts)] = ArchitectureRules.ContextDoesNotReachIntoOtherContexts,
        [nameof(ArchitectureRules.ContractsArePure)] = ArchitectureRules.ContractsArePure,
        [nameof(ArchitectureRules.MigratorIsNotUsedByOtherProjects)] = ArchitectureRules.MigratorIsNotUsedByOtherProjects,
        [nameof(ArchitectureRules.ContextMakesNoSynchronousCalls)] = ArchitectureRules.ContextMakesNoSynchronousCalls,
    };

    private static readonly Lazy<V2Catalog> LazyFixtures = new(() => new V2Catalog(
        modules:
        [
            Module("ArchFixture.Alpha.Domain"),
            Module("ArchFixture.Alpha.Api"),
            Module("ArchFixture.Alpha.Contracts"),
            Module("ArchFixture.Alpha.Migrator"),
            Module("ArchFixture.Beta.Domain"),
            Module("ArchFixture.Beta.Api"),
            Module("ArchFixture.Beta.Contracts"),
            Module("ArchFixture.Beta.Migrator"),
        ],
        buildingBlocks: [Load("CareBridge.BuildingBlocks.Contracts"), Load("ArchFixture.BuildingBlocks.Leaky")],
        legacyNamespaces: RepositoryLayout.LegacyProjectNames()));

    public static TheoryData<string> ContextRuleNames => [.. ContextRules.Keys];

    private static V2Catalog Fixtures => LazyFixtures.Value;

    [Theory]
    [MemberData(nameof(ContextRuleNames))]
    public void ContextRule_CleanContext_HasNoViolations(string ruleName)
    {
        var rule = ContextRules[ruleName](Fixtures, CleanContext);

        rule.ShouldNotBeNull();
        rule.Check(Fixtures.Architecture);
    }

    [Theory]
    [InlineData(nameof(ArchitectureRules.DomainIsInfrastructureFree), "ArchFixture.Beta.Domain.BetaGadget", "Microsoft.AspNetCore.Http.IResult")]
    [InlineData(nameof(ArchitectureRules.DomainIsInfrastructureFree), "ArchFixture.Beta.Domain.BetaDbContext", "Microsoft.EntityFrameworkCore.DbContext")]
    [InlineData(nameof(ArchitectureRules.DomainDoesNotDependOnApi), "ArchFixture.Beta.Domain.BetaGadget", "ArchFixture.Beta.Api.BetaGadgetEndpoint")]
    [InlineData(nameof(ArchitectureRules.ContextDoesNotReachIntoOtherContexts), "ArchFixture.Beta.Domain.BetaGadget", "ArchFixture.Alpha.Domain.AlphaWidget")]
    [InlineData(nameof(ArchitectureRules.ContextDoesNotReachIntoOtherContexts), "ArchFixture.Beta.Api.BetaGadgetEndpoint", "ArchFixture.Alpha.Api.AlphaWidgetEndpoint")]
    [InlineData(nameof(ArchitectureRules.ContextDoesNotReachIntoOtherContexts), "ArchFixture.Beta.Migrator.BetaGadgetSeeder", "ArchFixture.Alpha.Api.AlphaWidgetEndpoint")]
    [InlineData(nameof(ArchitectureRules.ContractsArePure), "ArchFixture.Beta.Contracts.BetaGadgetLeaked", "ArchFixture.Beta.Domain.BetaGadget")]
    [InlineData(nameof(ArchitectureRules.MigratorIsNotUsedByOtherProjects), "ArchFixture.Beta.Api.BetaGadgetEndpoint", "ArchFixture.Beta.Migrator.BetaGadgetSeeder")]
    [InlineData(nameof(ArchitectureRules.ContextMakesNoSynchronousCalls), "ArchFixture.Beta.Api.BetaAlphaLookup", "System.Net.Http.HttpClient")]
    public void ContextRule_DeliberateViolation_IsReported(string ruleName, string offendingType, string forbiddenDependency)
    {
        var rule = ContextRules[ruleName](Fixtures, ViolatingContext);

        rule.ShouldNotBeNull();
        ShouldReport(rule, offendingType, forbiddenDependency);
    }

    [Fact]
    public void ContextDoesNotReachIntoOtherContexts_OtherContextsContracts_AreAllowed()
    {
        // ArchFixture.Beta uses AlphaWidgetCreated from ArchFixture.Alpha.Contracts: that dependency is allowed.
        var rule = ArchitectureRules.ContextDoesNotReachIntoOtherContexts(Fixtures, ViolatingContext);

        rule.ShouldNotBeNull();
        var failures = Failures(rule);
        failures.ShouldNotBeEmpty();
        failures.ShouldAllBe(failure => !failure.Contains("AlphaWidgetCreated", StringComparison.Ordinal));
    }

    [Fact]
    public void NoLegacyDependencies_CleanAssemblies_HaveNoViolations()
    {
        foreach (var assembly in Fixtures.ModulesOf(CleanContext).Select(module => module.Assembly))
        {
            var rule = ArchitectureRules.NoLegacyDependencies(Fixtures, assembly);

            rule.ShouldNotBeNull();
            rule.Check(Fixtures.Architecture);
        }
    }

    [Fact]
    public void NoLegacyDependencies_DeliberateViolation_IsReported()
    {
        var rule = ArchitectureRules.NoLegacyDependencies(Fixtures, Fixtures.Assembly("ArchFixture.Beta.Domain"));

        rule.ShouldNotBeNull();
        ShouldReport(rule, "ArchFixture.Beta.Domain.BetaGadget", "CareBridge.Shared.Contracts.Enums.CaseStatus");
    }

    [Fact]
    public void BuildingBlockIsContextAgnostic_CleanBlock_HasNoViolations()
    {
        var rule = ArchitectureRules.BuildingBlockIsContextAgnostic(Fixtures, Fixtures.Assembly("CareBridge.BuildingBlocks.Contracts"));

        rule.ShouldNotBeNull();
        rule.Check(Fixtures.Architecture);
    }

    [Fact]
    public void BuildingBlockIsContextAgnostic_DeliberateViolation_IsReported()
    {
        var rule = ArchitectureRules.BuildingBlockIsContextAgnostic(Fixtures, Fixtures.Assembly("ArchFixture.BuildingBlocks.Leaky"));

        rule.ShouldNotBeNull();
        ShouldReport(rule, "ArchFixture.BuildingBlocks.Leaky.LeakyHelper", "ArchFixture.Alpha.Domain.AlphaWidget");
    }

    [Fact]
    public void NoCodeCreatesAPrincipal_CleanAssemblies_HaveNoViolations()
    {
        foreach (var assembly in Fixtures.ModulesOf(CleanContext).Select(module => module.Assembly))
        {
            var rule = ArchitectureRules.NoCodeCreatesAPrincipal(Fixtures, assembly);

            rule.ShouldNotBeNull();
            rule.Check(Fixtures.Architecture);
        }
    }

    [Fact]
    public void NoCodeCreatesAPrincipal_DeliberateViolation_IsReported()
    {
        var rule = ArchitectureRules.NoCodeCreatesAPrincipal(Fixtures, Fixtures.Assembly("ArchFixture.Beta.Api"));

        rule.ShouldNotBeNull();
        ShouldReport(rule, "ArchFixture.Beta.Api.BetaImpersonation", "System.Security.Claims.ClaimsIdentity");
    }

    [Fact]
    public void HostDoesNotReachIntoContexts_CleanHost_HasNoViolations()
    {
        // A host that uses only building blocks; the rule does not care what kind of project it is.
        var rule = ArchitectureRules.HostDoesNotReachIntoContexts(Fixtures, Fixtures.Assembly("CareBridge.BuildingBlocks.Contracts"));

        rule.ShouldNotBeNull();
        rule.Check(Fixtures.Architecture);
    }

    [Fact]
    public void HostDoesNotReachIntoContexts_DeliberateViolation_IsReported()
    {
        // ArchFixture.BuildingBlocks.Leaky uses ArchFixture.Alpha.Domain, as a BFF that reached into a context would.
        var rule = ArchitectureRules.HostDoesNotReachIntoContexts(Fixtures, Fixtures.Assembly("ArchFixture.BuildingBlocks.Leaky"));

        rule.ShouldNotBeNull();
        ShouldReport(rule, "ArchFixture.BuildingBlocks.Leaky.LeakyHelper", "ArchFixture.Alpha.Domain.AlphaWidget");
    }

    [Fact]
    public void NoCodeCreatesAPrincipal_TestHarness_IsExempt()
    {
        ArchitectureRules.NoCodeCreatesAPrincipal(V2Catalog.Repository, V2Catalog.Repository.Assembly(ArchitectureRules.TestingBuildingBlock))
            .ShouldBeNull();
    }

    private static void ShouldReport(IArchRule rule, string offendingType, string forbiddenDependency)
    {
        // The same assertion the real tests use must fail, so a violation in real code breaks the build...
        Should.Throw<FailedArchRuleException>(() => rule.Check(Fixtures.Architecture));

        // ...and the report must name the offending type and the forbidden dependency.
        Failures(rule).ShouldContain(
            failure => failure.Contains(offendingType, StringComparison.Ordinal)
                && failure.Contains(forbiddenDependency, StringComparison.Ordinal),
            $"Expected a violation of {offendingType} depending on {forbiddenDependency}.");
    }

    private static List<string> Failures(IArchRule rule) =>
    [
        .. rule.Evaluate(Fixtures.Architecture)
            .Where(result => !result.Passed)
            .Select(result => result.Description),
    ];

    private static ContextModule Module(string assemblyName)
    {
        var parsed = V2Catalog.ParseModuleName(assemblyName)
            ?? throw new ArgumentException($"{assemblyName} is not a context module name.", nameof(assemblyName));
        return new ContextModule(parsed.Context, parsed.Layer, Load(assemblyName));
    }

    private static Assembly Load(string assemblyName) => Assembly.Load(new AssemblyName(assemblyName));
}
