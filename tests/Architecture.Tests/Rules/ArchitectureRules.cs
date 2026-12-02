using System.Reflection;
using System.Text.RegularExpressions;
using Architecture.Tests.Catalog;
using ArchUnitNET.Fluent;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Architecture.Tests.Rules;

/// <summary>
/// The v2 architecture rules (ADR-014). Each method builds an ArchUnitNET rule for one context or one assembly
/// of a <see cref="V2Catalog"/>, so the same rule runs against the real code and against the fixtures that
/// prove it fails. A method returns <see langword="null"/> when there is nothing to check, for example
/// cross-context isolation while only one context exists.
/// </summary>
internal static class ArchitectureRules
{
    /// <summary>
    /// Root namespaces that count as infrastructure: web, persistence, messaging, hosting, configuration,
    /// telemetry and the infrastructure building blocks. A Domain project depends on the base class library only.
    /// </summary>
    internal static readonly IReadOnlyList<string> InfrastructureNamespaces =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data",
        "Microsoft.Extensions",
        "System.Data",
        "System.Net.Http",
        "Npgsql",
        "Wolverine",
        "JasperFx",
        "Azure",
        "RabbitMQ",
        "MassTransit",
        "Dapper",
        "Grpc",
        "Yarp",
        "OpenTelemetry",
        "Serilog",
        "CareBridge.BuildingBlocks.Api",
        "CareBridge.BuildingBlocks.Data",
        "CareBridge.BuildingBlocks.Messaging",
        "CareBridge.BuildingBlocks.Observability",
    ];

    /// <summary>Rule 1: a Domain project does not depend on ASP.NET Core, EF Core or other infrastructure.</summary>
    public static IArchRule? DomainIsInfrastructureFree(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var domain = catalog.Find(context, ContextLayer.Domain);
        return domain is null
            ? null
            : Types().That().ResideInAssembly(domain.Assembly)
                .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(NamespacePattern(InfrastructureNamespaces))
                .Because($"{domain.Name} must stay pure: no ASP.NET Core, EF Core, messaging or other infrastructure (ADR-014)");
    }

    /// <summary>Rule 2: a Domain project does not depend on any Api project, including its own.</summary>
    public static IArchRule? DomainDoesNotDependOnApi(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var domain = catalog.Find(context, ContextLayer.Domain);
        var apis = AssembliesOf(catalog.Modules.Where(module => module.Layer == ContextLayer.Api));
        return domain is null || apis.Length == 0
            ? null
            : Types().That().ResideInAssembly(domain.Assembly)
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(apis[0], apis[1..])
                .Because($"{domain.Name} is the inner layer; the Api depends on the Domain, never the reverse (ADR-014)");
    }

    /// <summary>
    /// Rule 3: no project of a context depends on another context's Domain or Api. Other contexts' Contracts and
    /// the building blocks are allowed.
    /// </summary>
    public static IArchRule? ContextDoesNotReachIntoOtherContexts(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var own = AssembliesOf(catalog.ModulesOf(context));
        var foreignInternals = AssembliesOf(catalog.Modules.Where(module =>
            module.Context != context && module.Layer is ContextLayer.Domain or ContextLayer.Api));

        return own.Length == 0 || foreignInternals.Length == 0
            ? null
            : Types().That().ResideInAssembly(own[0], own[1..])
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(foreignInternals[0], foreignInternals[1..])
                .Because($"{context} may use other contexts only through their *.Contracts integration events (ADR-014)");
    }

    /// <summary>
    /// Rule 4: a Contracts project holds integration events only. It does not depend on any Domain or Api
    /// project, including its own, or on infrastructure.
    /// </summary>
    public static IArchRule? ContractsArePure(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var contracts = catalog.Find(context, ContextLayer.Contracts);
        if (contracts is null)
        {
            return null;
        }

        var internals = AssembliesOf(catalog.Modules.Where(module => module.Layer is ContextLayer.Domain or ContextLayer.Api));
        var rule = Types().That().ResideInAssembly(contracts.Assembly)
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(NamespacePattern(InfrastructureNamespaces));

        return (internals.Length == 0
                ? rule
                : rule.AndShould().NotDependOnAnyTypesThat().ResideInAssembly(internals[0], internals[1..]))
            .Because($"{contracts.Name} is shared with other contexts, so it must not leak Domain, Api or infrastructure types (ADR-014)");
    }

    /// <summary>Rule 5: v2 code does not depend on the v0.6 legacy services, gateway, shared libraries or tools.</summary>
    public static IArchRule? NoLegacyDependencies(V2Catalog catalog, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(assembly);

        return catalog.LegacyNamespaces.Count == 0
            ? null
            : Types().That().ResideInAssembly(assembly)
                .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(NamespacePattern(catalog.LegacyNamespaces))
                .Because($"{assembly.GetName().Name} is v2 code; legacy code is replaced by the strangler rewrite, not reused (ADR-013)");
    }

    /// <summary>Rule 6: a building block does not depend on any context.</summary>
    public static IArchRule? BuildingBlockIsContextAgnostic(V2Catalog catalog, Assembly buildingBlock)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(buildingBlock);

        var contexts = AssembliesOf(catalog.Modules);
        return contexts.Length == 0
            ? null
            : Types().That().ResideInAssembly(buildingBlock)
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(contexts[0], contexts[1..])
                .Because($"{buildingBlock.GetName().Name} is shared by every context, so it must not know about any of them");
    }

    /// <summary>Builds an anchored pattern that matches each namespace and everything below it.</summary>
    internal static string NamespacePattern(IEnumerable<string> rootNamespaces) =>
        $"^({string.Join('|', rootNamespaces.Select(Regex.Escape))})(\\..+)?$";

    private static Assembly[] AssembliesOf(IEnumerable<ContextModule> modules) =>
        [.. modules.Select(module => module.Assembly)];
}
