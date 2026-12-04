using System.Reflection;
using Audit.Api.Features.RecordEvents;
using CareBridge.BuildingBlocks.Contracts;

namespace Audit.Api.Tests.Features;

/// <summary>
/// The audit consumer subscribes to every integration event (event-contract-policy.md section 7), without Docker: every
/// Contracts project under src/Contexts is audited, audit's own with the BFF's access events (#85) included, and every
/// event they declare, which is every committed event schema under contracts/events.
/// </summary>
public sealed class AuditedEventsTests
{
    private static readonly string RepositoryRoot = typeof(AuditedEventsTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RepositoryRoot")
        .Value!;

    [Fact]
    public void ContractAssemblies_AreTheContractsOfEveryContext()
    {
        var contractProjects = Directory.GetDirectories(Path.Combine(RepositoryRoot, "src", "Contexts"))
            .SelectMany(context => Directory.GetDirectories(context, "*.Contracts"))
            .Select(Path.GetFileName)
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
    public void Types_MatchEveryCommittedEventSchema()
    {
        // contracts/events holds the JSON Schema of every published event (Contracts.Tests keeps it in step with the code).
        var committed = Directory.GetFiles(Path.Combine(RepositoryRoot, "contracts", "events"), "*.schema.json")
            .Select(path => Path.GetFileName(path)[..^".schema.json".Length])
            .Order(StringComparer.Ordinal);

        AuditedEvents.Types.Select(type => IntegrationEventDescriptor.For(type).MessageTypeName).Order(StringComparer.Ordinal)
            .ShouldBe(committed);

        // The contexts' 20 events and the access event the BFF publishes.
        AuditedEvents.Types.Count.ShouldBe(21);
        AuditedEvents.Types.ShouldContain(typeof(Audit.Contracts.PatientRecordAccessed));
    }
}
