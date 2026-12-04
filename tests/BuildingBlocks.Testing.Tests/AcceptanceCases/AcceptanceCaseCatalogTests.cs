using CareBridge.BuildingBlocks.Testing.AcceptanceCases;

namespace BuildingBlocks.Testing.Tests.AcceptanceCases;

public sealed class AcceptanceCaseCatalogTests
{
    private const string ThresholdCatalog = "caregap/threshold-evaluator";

    public static TheoryData<CatalogCase<AcceptanceCase>> ActiveThresholdCases =>
        AcceptanceCaseCatalog.TheoryData<AcceptanceCase>(ThresholdCatalog);

    [Fact]
    public void Root_InThisRepository_IsTheTestsAcceptanceCasesFolder()
    {
        var root = AcceptanceCaseCatalog.Root;

        File.Exists(Path.Combine(root, "acceptance-catalog.schema.json")).ShouldBeTrue(root);
    }

    [Fact]
    public void List_InThisRepository_FindsTheLegacyCatalogs()
    {
        var catalogs = AcceptanceCaseCatalog.List();

        catalogs.ShouldBe(
        [
            "appointment/appointment-state-transitions",
            "audit/audit-event-handler",
            "audit/audit-event-mapper",
            "audit/in-memory-audit-store",
            "caregap/threshold-evaluator",
            "task/alert-to-task-mapping",
            "task/task-state-transitions",
        ]);
    }

    [Fact]
    public void Load_ThresholdCatalog_ReadsMetadataAndCases()
    {
        var catalog = AcceptanceCaseCatalog.Load<AcceptanceCase>(ThresholdCatalog);

        catalog.ShouldSatisfyAllConditions(
            () => catalog.Catalog.ShouldBe(ThresholdCatalog),
            () => catalog.LegacySource.ShouldEndWith("ThresholdEvaluatorTests.cs"),
            () => catalog.Cases.Count.ShouldBe(19),
            () => catalog["TE-17"].Status.ShouldBe(AcceptanceCaseStatus.Superseded),
            () => catalog["TE-01"].Extra!.ShouldContainKey("examples"));
    }

    [Fact]
    public void Load_UnknownCatalog_ThrowsFileNotFound()
    {
        Should.Throw<FileNotFoundException>(() => AcceptanceCaseCatalog.Load<AcceptanceCase>("nowhere/nothing"));
    }

    [Fact]
    public void Indexer_UnknownCaseId_ThrowsKeyNotFound()
    {
        var catalog = AcceptanceCaseCatalog.Load<AcceptanceCase>(ThresholdCatalog);

        Should.Throw<KeyNotFoundException>(() => catalog["TE-99"]);
    }

    [Fact]
    public void TheoryData_ByDefault_SkipsSupersededCases()
    {
        var active = AcceptanceCaseCatalog.TheoryData<AcceptanceCase>(ThresholdCatalog);

        var all = AcceptanceCaseCatalog.TheoryData<AcceptanceCase>(ThresholdCatalog, includeSuperseded: true);

        active.ShouldSatisfyAllConditions(
            () => active.Count.ShouldBe(18),
            () => all.Count.ShouldBe(19));
    }

    [Theory]
    [MemberData(nameof(ActiveThresholdCases))]
    public void TheoryData_EachRow_ResolvesItsCase(CatalogCase<AcceptanceCase> testCase)
    {
        var resolved = testCase.Case;

        resolved.ShouldSatisfyAllConditions(
            () => resolved.Id.ShouldBe(testCase.Id),
            () => resolved.Status.ShouldBe(AcceptanceCaseStatus.Active),
            () => testCase.ToString().ShouldBe($"{resolved.Id} {resolved.LegacyTest}"));
    }
}
