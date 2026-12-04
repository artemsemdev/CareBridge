using System.Reflection;
using Audit.Api.Features.RecordEvents;
using CareBridge.BuildingBlocks.Contracts;

namespace Audit.Api.Tests.Features;

/// <summary>
/// The audit consumer subscribes to every integration event of every other context (event-contract-policy.md section 7),
/// without Docker: every Contracts project under src/Contexts is audited, and every event they declare, which is every
/// committed event schema under contracts/events.
/// </summary>
public sealed class AuditedEventsTests
{
    private static readonly string RepositoryRoot = typeof(AuditedEventsTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RepositoryRoot")
        .Value!;

    [Fact]
    public void ContractAssemblies_AreTheContractsOfEveryOtherContext()
    {
        var contractProjects = Directory.GetDirectories(Path.Combine(RepositoryRoot, "src", "Contexts"))
            .SelectMany(context => Directory.GetDirectories(context, "*.Contracts"))
            .Select(Path.GetFileName)
            .Where(name => name != "Audit.Contracts")
            .Order(StringComparer.Ordinal);

        // A new context's Contracts project is referenced by Audit.Api and added to AuditedEvents.ContractAssemblies.
        AuditedEvents.ContractAssemblies.Select(assembly => assembly.GetName().Name).Order(StringComparer.Ordinal)
            .ShouldBe(contractProjects);
    }

    [Fact]
    public void Types_AreEveryIntegrationEventOfThoseAssemblies()
    {
        var declared = AuditedEvents.ContractAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => typeof(IIntegrationEvent).IsAssignableFrom(type) && !type.IsAbstract);

        AuditedEvents.Types.ShouldBe(declared, ignoreOrder: true);
    }

    [Fact]
    public void Types_MatchEveryCommittedEventSchema_ExceptAudits()
    {
        // contracts/events holds the JSON Schema of every published event (Contracts.Tests keeps it in step with the code).
        var committed = Directory.GetFiles(Path.Combine(RepositoryRoot, "contracts", "events"), "*.schema.json")
            .Select(path => Path.GetFileName(path)[..^".schema.json".Length])
            .Where(name => !name.StartsWith("carebridge.audit.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        AuditedEvents.Types.Select(type => IntegrationEventDescriptor.For(type).MessageTypeName).Order(StringComparer.Ordinal)
            .ShouldBe(committed);
        AuditedEvents.Types.Count.ShouldBe(20);
    }
}
