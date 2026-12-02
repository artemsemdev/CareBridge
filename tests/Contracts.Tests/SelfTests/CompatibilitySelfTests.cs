using Contracts.Tests.Schemas;

namespace Contracts.Tests.SelfTests;

/// <summary>
/// Proves that the compatibility check works: the schemas of ContractFixture.Baseline are written to a temporary
/// folder as the committed contracts, and the same <see cref="EventSchemaStore"/> calls that
/// <see cref="EventContractTests"/> makes must reject every breaking change in ContractFixture.Current and accept the
/// compatible ones. Without these tests a check that compares nothing would pass silently.
/// </summary>
public sealed class CompatibilitySelfTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("carebridge-contracts-");
    private readonly EventSchemaStore _store;

    public CompatibilitySelfTests()
    {
        _store = new EventSchemaStore(_directory.FullName);
        foreach (var descriptor in FixtureCatalogs.Baseline.Events)
        {
            _store.Write(descriptor);
        }
    }

    [Theory]
    [InlineData("carebridge.fixture.field-removed.v1", nameof(SchemaChangeKind.PropertyRemoved), "$.routeCode")]
    [InlineData("carebridge.fixture.field-renamed.v1", nameof(SchemaChangeKind.PropertyRemoved), "$.deliveredAt")]
    [InlineData("carebridge.fixture.field-renamed.v1", nameof(SchemaChangeKind.RequiredPropertyAdded), "$.handedOverAt")]
    [InlineData("carebridge.fixture.type-changed.v1", nameof(SchemaChangeKind.TypeChanged), "$.weightGrams")]
    [InlineData("carebridge.fixture.type-changed.v1", nameof(SchemaChangeKind.FormatChanged), "$.depotId")]
    [InlineData("carebridge.fixture.required-field-added.v1", nameof(SchemaChangeKind.RequiredPropertyAdded), "$.returnDepotId")]
    [InlineData("carebridge.fixture.made-optional.v1", nameof(SchemaChangeKind.TypeChanged), "$.holdId")]
    [InlineData("carebridge.fixture.made-optional.v1", nameof(SchemaChangeKind.PropertyNoLongerRequired), "$.holdId")]
    [InlineData("carebridge.fixture.enum-value-removed.v1", nameof(SchemaChangeKind.EnumValueRemoved), "$.status")]
    [InlineData("carebridge.fixture.enum-value-added.v1", nameof(SchemaChangeKind.EnumValueAdded), "$.priority")]
    [InlineData("carebridge.fixture.nested-field-removed.v1", nameof(SchemaChangeKind.PropertyRemoved), "$.stops[].sequence")]
    public void Check_BreakingChangeWithoutVersionBump_IsRejected(string messageType, string kind, string path)
    {
        var check = _store.Check(FixtureCatalogs.Current.Find(messageType));

        check.ShouldSatisfyAllConditions(
            () => check.State.ShouldBe(CommittedSchemaState.Breaking),
            () => check.BreakingChanges.ShouldContain(change => change.Kind.ToString() == kind && change.Path == path));
    }

    [Theory]
    [InlineData("carebridge.fixture.optional-field-added.v1", nameof(CommittedSchemaState.Outdated))]
    [InlineData("carebridge.fixture.unchanged.v1", nameof(CommittedSchemaState.UpToDate))]
    [InlineData("carebridge.fixture.version-bumped.v2", nameof(CommittedSchemaState.Missing))]
    [InlineData("carebridge.fixture.brand-new.v1", nameof(CommittedSchemaState.Missing))]
    public void Check_CompatibleChange_IsAccepted(string messageType, string state)
    {
        var check = _store.Check(FixtureCatalogs.Current.Find(messageType));

        check.ShouldSatisfyAllConditions(
            () => check.State.ToString().ShouldBe(state),
            () => check.BreakingChanges.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("carebridge.fixture.field-removed.v1")]
    [InlineData("carebridge.fixture.enum-value-added.v1")]
    [InlineData("carebridge.fixture.nested-field-removed.v1")]
    public void Export_BreakingChange_LeavesCommittedSchemaUntouched(string messageType)
    {
        var descriptor = FixtureCatalogs.Current.Find(messageType);
        var committed = File.ReadAllText(_store.PathOf(descriptor));

        _store.Export(descriptor);

        File.ReadAllText(_store.PathOf(descriptor)).ShouldBe(committed);
    }

    [Theory]
    [InlineData("carebridge.fixture.optional-field-added.v1")]
    [InlineData("carebridge.fixture.version-bumped.v2")]
    [InlineData("carebridge.fixture.brand-new.v1")]
    public void Export_CompatibleChange_WritesCurrentSchema(string messageType)
    {
        var descriptor = FixtureCatalogs.Current.Find(messageType);

        _store.Export(descriptor);

        _store.Check(descriptor).State.ShouldBe(CommittedSchemaState.UpToDate);
    }

    [Fact]
    public void FindOrphans_RetiredVersion_IsReported()
    {
        var orphans = _store.FindOrphans(FixtureCatalogs.Current.Events);

        orphans.ShouldBe(["carebridge.fixture.version-bumped.v1.schema.json"]);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
