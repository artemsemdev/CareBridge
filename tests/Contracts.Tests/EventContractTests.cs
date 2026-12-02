using Contracts.Tests.Catalog;
using Contracts.Tests.Phi;
using Contracts.Tests.Schemas;

namespace Contracts.Tests;

/// <summary>
/// Checks every integration event in every <c>*.Contracts</c> assembly under <c>src/Contexts</c> and
/// <c>src/BuildingBlocks</c> (<see cref="EventCatalog.Repository"/>): a valid wire identity, a Verify snapshot of its
/// JSON Schema, backward compatibility with the committed schema in <c>contracts/events/</c>, and the PHI policy.
/// New events are covered without editing this class. Per-event theories are skipped while no context exists (M3).
/// </summary>
/// <remarks>
/// To export new or additively changed schemas and accept their snapshots, run locally:
/// <code>CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests</code>
/// </remarks>
public sealed class EventContractTests
{
    private static EventCatalog Catalog => EventCatalog.Repository;

    private static EventSchemaStore Store => new(ContractsLayout.EventSchemasDirectory);

    public static TheoryData<string> Events => [.. Catalog.Events.Select(descriptor => descriptor.MessageTypeName)];

    [Fact]
    public void ContractsAssemblies_AreDiscovered()
    {
        var assemblies = Catalog.Assemblies.Select(assembly => assembly.GetName().Name);

        assemblies.ShouldContain("CareBridge.BuildingBlocks.Contracts");
    }

    [Fact]
    public void Events_DeclareAValidAndUniqueWireIdentity()
    {
        var problems = Catalog.Problems;

        problems.ShouldBeEmpty(
            "Every IIntegrationEvent must be public and carry a unique "
            + "[IntegrationEvent(\"carebridge.<context>.<event>\", version: N)]:\n" + string.Join('\n', problems));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Events))]
    public Task Schema_MatchesSnapshot(string messageType)
    {
        var descriptor = Catalog.Find(messageType);
        var schema = EventSchemas.ExportText(descriptor);

        // Export mode accepts the new snapshot together with the exported schema, but never for a breaking change.
        var accept = SchemaExportMode.IsEnabled && Store.Check(descriptor).State is not CommittedSchemaState.Breaking;

        return Verify(schema, extension: "json")
            .UseDirectory("Snapshots")
            .UseFileName($"{messageType}.schema")
            .AutoVerify(_ => accept, includeBuildServer: false);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Events))]
    public void Schema_IsBackwardCompatibleWithCommittedVersion(string messageType)
    {
        var check = Store.Check(Catalog.Find(messageType));

        check.BreakingChanges.ShouldBeEmpty(
            $"{messageType} breaks consumers of contracts/events/{check.Event.SchemaFileName}. Within a version only "
            + "optional properties may be added. Declare the change as a new version on a new CLR type instead "
            + "(see docs/architecture/event-contract-policy.md):\n" + string.Join('\n', check.BreakingChanges));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Events))]
    public void Schema_IsCommittedAndCurrent(string messageType)
    {
        var descriptor = Catalog.Find(messageType);

        var check = SchemaExportMode.IsEnabled ? Store.Export(descriptor) : Store.Check(descriptor);

        // A breaking change is reported by Schema_IsBackwardCompatibleWithCommittedVersion, and export never writes it.
        CommittedSchemaState[] accepted = SchemaExportMode.IsEnabled
            ? [CommittedSchemaState.UpToDate, CommittedSchemaState.Missing, CommittedSchemaState.Outdated, CommittedSchemaState.Breaking]
            : [CommittedSchemaState.UpToDate, CommittedSchemaState.Breaking];
        check.State.ShouldBeOneOf(
            accepted,
            $"contracts/events/{descriptor.SchemaFileName} is {check.State.ToString().ToLowerInvariant()}. Export it "
            + $"locally with '{SchemaExportMode.VariableName}=true dotnet test tests/Contracts.Tests' and commit it.");
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Events))]
    public void Event_CarriesNoPhi(string messageType)
    {
        var violations = PhiGuard.Inspect(Catalog.Find(messageType), PhiPolicy.Default);

        violations.ShouldBeEmpty(
            $"{messageType} may carry PHI. Events carry identifiers, codes, statuses and timestamps only "
            + "(docs/architecture/event-contract-policy.md):\n" + string.Join('\n', violations));
    }

    [Fact]
    public void CommittedSchemas_AllBelongToACurrentEvent()
    {
        var orphans = Store.FindOrphans(Catalog.Events);

        orphans.ShouldBeEmpty(
            "These committed schemas belong to no current event version. Keep publishing the old version until its "
            + "deprecation window ends, then delete the file and record the retirement in the policy doc:\n"
            + string.Join('\n', orphans));
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers()
    {
        var misused = SchemaExportMode.IsRequested && SchemaExportMode.IsBuildServer;

        misused.ShouldBeFalse(
            $"{SchemaExportMode.VariableName} is a local step. CI must only compare schemas, never write them.");
    }
}
