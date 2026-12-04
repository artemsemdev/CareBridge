using System.Reflection;
using System.Text.RegularExpressions;
using Architecture.Tests.Catalog;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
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
        "CareBridge.BuildingBlocks.Security",
    ];

    /// <summary>The test harness building block: the only v2 assembly that may create principals (persona principals, test tokens).</summary>
    internal const string TestingBuildingBlock = "CareBridge.BuildingBlocks.Testing";

    /// <summary>The BFF (#49), the one v2 host that is an OpenID Connect client and keeps server-side sessions.</summary>
    internal const string BffAssembly = "CareBridge.Bff";

    /// <summary>
    /// The BFF's namespaces that handle the session the OIDC handler creates: <c>Authentication</c> trims the validated ID
    /// token's identity to the claims the BFF keeps, and <c>Sessions</c> stores and reads the cookie handler's tickets
    /// (<c>ITicketStore</c>). Only these may use <see cref="BffSessionTypes"/>.
    /// </summary>
    internal static readonly IReadOnlyList<string> BffSessionNamespaces = ["CareBridge.Bff.Authentication", "CareBridge.Bff.Sessions"];

    /// <summary>The principal types the BFF's session code may use: the identity it trims and the tickets it stores.</summary>
    internal static readonly IReadOnlyList<string> BffSessionTypes =
    [
        "System.Security.Claims.ClaimsIdentity",
        "Microsoft.AspNetCore.Authentication.AuthenticationTicket",
    ];

    /// <summary>
    /// Types whose use means code builds an authenticated identity or ticket itself instead of receiving one from the
    /// JwtBearer handler: claims identities, generic identities and principals, authentication tickets and custom
    /// authentication handlers.
    /// </summary>
    internal static readonly IReadOnlyList<string> PrincipalFactoryTypes =
    [
        "System.Security.Claims.ClaimsIdentity",
        "Microsoft.IdentityModel.Tokens.CaseSensitiveClaimsIdentity",
        "System.Security.Principal.GenericIdentity",
        "System.Security.Principal.GenericPrincipal",
        "Microsoft.AspNetCore.Authentication.AuthenticationTicket",
        "Microsoft.AspNetCore.Authentication.AuthenticationHandler`1",
    ];

    /// <summary>Rule 1: a Domain project does not depend on ASP.NET Core, EF Core or other infrastructure.</summary>
    public static IArchRule? DomainIsInfrastructureFree(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var domain = catalog.Find(context, ContextLayer.Domain);
        return domain is null
            ? null
            : TypesIn(domain.Assembly)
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
            : TypesIn(domain.Assembly)
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(apis[0], apis[1..])
                .Because($"{domain.Name} is the inner layer; the Api depends on the Domain, never the reverse (ADR-014)");
    }

    /// <summary>
    /// Rule 3: no project of a context, its Migrator included, depends on another context's Domain or Api. Other
    /// contexts' Contracts and the building blocks are allowed. (Another context's Migrator is covered by rule 7.)
    /// </summary>
    public static IArchRule? ContextDoesNotReachIntoOtherContexts(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var own = AssembliesOf(catalog.ModulesOf(context));
        var foreignInternals = AssembliesOf(catalog.Modules.Where(module =>
            module.Context != context && module.Layer is ContextLayer.Domain or ContextLayer.Api));

        return own.Length == 0 || foreignInternals.Length == 0
            ? null
            : TypesIn(own[0], own[1..])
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
        if (contracts is null || HasNoCheckedTypes(catalog, contracts.Assembly))
        {
            return null;
        }

        var internals = AssembliesOf(catalog.Modules.Where(module => module.Layer is ContextLayer.Domain or ContextLayer.Api));
        var rule = TypesIn(contracts.Assembly)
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

        return catalog.LegacyNamespaces.Count == 0 || HasNoCheckedTypes(catalog, assembly)
            ? null
            : TypesIn(assembly)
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
            : TypesIn(buildingBlock)
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(contexts[0], contexts[1..])
                .Because($"{buildingBlock.GetName().Name} is shared by every context, so it must not know about any of them");
    }

    /// <summary>
    /// Rule 7: nothing depends on a context's Migrator. The Migrator is an entry point that the AppHost (and the
    /// deployment's migration job) runs before the Api; it may use its own Api for the DbContext, never the reverse,
    /// and no other context, building block or Contracts project may use it either.
    /// </summary>
    public static IArchRule? MigratorIsNotUsedByOtherProjects(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var migrator = catalog.Find(context, ContextLayer.Migrator);
        if (migrator is null)
        {
            return null;
        }

        var others = catalog.AllAssemblies.Where(assembly => assembly != migrator.Assembly).ToArray();
        return others.Length == 0
            ? null
            : TypesIn(others[0], others[1..])
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(migrator.Assembly)
                .Because($"{migrator.Name} runs before the Api and is deployed on its own, so no other project may depend on it");
    }

    /// <summary>
    /// Rule 8: no code creates a principal (ADR-018 §3, "no mock authentication anywhere"). Only the JwtBearer handler
    /// turns a validated token into an identity, so v2 code never constructs a claims identity, a generic identity or
    /// principal, or an authentication ticket, and never implements an authentication handler. The test harness
    /// (<see cref="TestingBuildingBlock"/>) is exempt: it is referenced by test projects only.
    /// </summary>
    public static IArchRule? NoCodeCreatesAPrincipal(V2Catalog catalog, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(assembly);

        var name = assembly.GetName().Name;
        if (name == TestingBuildingBlock || HasNoCheckedTypes(catalog, assembly))
        {
            return null;
        }

        if (name != BffAssembly)
        {
            return TypesIn(assembly)
                .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(TypeNamePattern(PrincipalFactoryTypes))
                .Because($"{name} must take the user only from the validated token: no mock authentication (ADR-018 §3)");
        }

        // The BFF takes the user from the ID token that the OpenID Connect handler has validated and keeps it in the
        // cookie handler's server-side ticket. Its session code handles that identity and those tickets; nothing else
        // in it may, and none of it may create generic principals or implement an authentication handler.
        var everywhere = PrincipalFactoryTypes.Except(BffSessionTypes, StringComparer.Ordinal);
        return TypesIn(assembly)
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(TypeNamePattern(everywhere))
            .Because($"{name} takes the user only from the OIDC handler's validated ID token: no mock authentication (ADR-018 §3)")
            .And(Types().That().ResideInAssembly(assembly)
                .And().DoNotResideInNamespaceMatching(NamespacePattern(BffSessionNamespaces.Concat(GeneratedNamespaces)))
                .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(TypeNamePattern(BffSessionTypes))
                .Because($"only {string.Join(" and ", BffSessionNamespaces)} handle the session's identity and tickets (ADR-018 §1)"));
    }

    /// <summary>
    /// Rule 9: a host outside the contexts (the BFF, its migrator) does not depend on any context's Domain, Api or
    /// Migrator. It reaches a context only over HTTP through its route table (ADR-018 §1), and may use the building
    /// blocks, ServiceDefaults and, if ever needed, a context's Contracts.
    /// </summary>
    public static IArchRule? HostDoesNotReachIntoContexts(V2Catalog catalog, Assembly host)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(host);

        var internals = AssembliesOf(catalog.Modules.Where(module => module.Layer is not ContextLayer.Contracts));
        return internals.Length == 0
            ? null
            : TypesIn(host)
                .Should().NotDependOnAnyTypesThat().ResideInAssembly(internals[0], internals[1..])
                .Because($"{host.GetName().Name} talks to the contexts over HTTP only, never through their Domain, Api or Migrator (ADR-014, ADR-018)");
    }

    /// <summary>
    /// The types a context would need to call another service synchronously: an HTTP client, its factory, its message
    /// handlers and the <c>AddHttpClient</c> registrations, and a gRPC client.
    /// </summary>
    internal static readonly IReadOnlyList<string> OutboundCallTypes =
    [
        "System.Net.Http.HttpClient",
        "System.Net.Http.HttpMessageInvoker",
        "System.Net.Http.HttpMessageHandler",
        "System.Net.Http.DelegatingHandler",
        "System.Net.Http.HttpClientHandler",
        "System.Net.Http.SocketsHttpHandler",
        "System.Net.Http.IHttpClientFactory",
        "Microsoft.Extensions.DependencyInjection.HttpClientFactoryServiceCollectionExtensions",
        "Microsoft.Extensions.DependencyInjection.IHttpClientBuilder",
        "Grpc.Net.Client.GrpcChannel",
        "Grpc.Core.ClientBase",
    ];

    /// <summary>
    /// Rule 10: no project of a context calls another service synchronously (#79, ADR-014, ADR-016). Contexts learn
    /// about each other only from integration events, so a context never holds an HTTP or gRPC client: the v0.6 Care Plan
    /// Service looked alerts up over HTTP inside an event handler (F9), which tied its availability to the other
    /// service's. The BFF calls the contexts over HTTP and is not a context; tools such as the device simulator are not
    /// either.
    /// </summary>
    public static IArchRule? ContextMakesNoSynchronousCalls(V2Catalog catalog, string context)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var own = AssembliesOf(catalog.ModulesOf(context));
        return own.Length == 0
            ? null
            : TypesIn(own[0], own[1..])
                .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(TypeNamePattern(OutboundCallTypes))
                .Because($"{context} learns about other contexts only from their integration events, never from a synchronous call (ADR-014, ADR-016)");
    }

    /// <summary>
    /// Namespaces of types that a source generator emits, under the same full name, into every assembly that references
    /// it: JasperFx's generator adds <c>JasperFx.Generated.DiscoveredEventModels</c> to every assembly that references
    /// Wolverine, such as the messaging building block and each context's Api. ArchUnitNET resolves a type by its full
    /// name, so one assembly's copy would appear to depend on another assembly's copy. Their types are not checked.
    /// </summary>
    internal static readonly IReadOnlyList<string> GeneratedNamespaces = ["JasperFx.Generated"];

    /// <summary>Builds an anchored pattern that matches each namespace and everything below it.</summary>
    internal static string NamespacePattern(IEnumerable<string> rootNamespaces) =>
        $"^({string.Join('|', rootNamespaces.Select(Regex.Escape))})(\\..+)?$";

    /// <summary>Builds an anchored pattern that matches exactly the given full type names.</summary>
    internal static string TypeNamePattern(IEnumerable<string> fullNames) =>
        $"^({string.Join('|', fullNames.Select(Regex.Escape))})$";

    /// <summary>Selects the types of the given assemblies that the rules check: all but the generated ones.</summary>
    private static GivenTypesConjunction TypesIn(Assembly assembly, params Assembly[] moreAssemblies) =>
        Types().That().ResideInAssembly(assembly, moreAssemblies)
            .And().DoNotResideInNamespaceMatching(NamespacePattern(GeneratedNamespaces));

    /// <summary>
    /// Tells whether an assembly has no types for the rules to check. A context that publishes no integration events
    /// keeps an empty Contracts project (Audit.Contracts: the audit log only consumes, #84); ArchUnitNET refuses a
    /// rule that selects nothing, so the rules that would only look at such an assembly are not built for it.
    /// </summary>
    private static bool HasNoCheckedTypes(V2Catalog catalog, Assembly assembly)
    {
        var name = assembly.GetName().FullName;
        var generated = new Regex(NamespacePattern(GeneratedNamespaces));
        return !catalog.Architecture.Types.Any(type =>
            type.Assembly.FullName == name && !generated.IsMatch(type.Namespace.FullName));
    }

    private static Assembly[] AssembliesOf(IEnumerable<ContextModule> modules) =>
        [.. modules.Select(module => module.Assembly)];
}
