using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;

namespace AcceptanceCases.Tests;

/// <summary>
/// Checks every catalog under tests/AcceptanceCases: it loads, it has the expected number of cases, superseded cases
/// say why, and each case traces back to a legacy test that still exists, one case per legacy test.
/// </summary>
public sealed partial class CatalogIntegrityTests
{
    /// <summary>The catalogs and their case counts from test strategy §9: 19 threshold cases and 44 audit cases.</summary>
    public static TheoryData<string, int> Catalogs => new()
    {
        { "caregap/threshold-evaluator", 19 },
        { "audit/audit-event-mapper", 19 },
        { "audit/in-memory-audit-store", 18 },
        { "audit/audit-event-handler", 7 },
    };

    public static TheoryData<string> CatalogNames => [.. Catalogs.Select(row => (string)row.Data.Item1)];

    [Fact]
    public void List_AllCatalogFiles_AreRegisteredHere()
    {
        var files = AcceptanceCaseCatalog.List();

        files.ShouldBe(CatalogNames.Select(row => row.Data).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void Load_Catalog_HasTheExpectedNumberOfCases(string catalog, int expectedCases)
    {
        var cases = AcceptanceCaseCatalog.Load<AcceptanceCase>(catalog).Cases;

        cases.Count.ShouldBe(expectedCases);
    }

    [Theory]
    [MemberData(nameof(CatalogNames))]
    public void Load_Catalog_EveryCaseIsComplete(string catalog)
    {
        var cases = AcceptanceCaseCatalog.Load<AcceptanceCase>(catalog).Cases;

        cases.ShouldSatisfyAllConditions(
            () => cases.Select(c => c.Id[..2]).Distinct().Count().ShouldBe(1, "one ID prefix per catalog"),
            () => cases.ShouldAllBe(c => IdPattern().IsMatch(c.Id)),
            () => cases.ShouldAllBe(c => c.LegacyTest.Length > 0 && c.Description.Length > 0),
            () => cases.Where(c => c.Status == AcceptanceCaseStatus.Superseded)
                .ShouldAllBe(c => !string.IsNullOrWhiteSpace(c.SupersededReason)),
            () => cases.ShouldAllBe(c => c.Extra != null && (c.Extra.ContainsKey("examples") || c.Extra.ContainsKey("then"))));
    }

    [Theory]
    [MemberData(nameof(CatalogNames))]
    public void Load_Catalog_PortsEveryLegacyTestExactlyOnce(string catalog)
    {
        var loaded = AcceptanceCaseCatalog.Load<AcceptanceCase>(catalog);
        var source = Path.Combine(AcceptanceCaseCatalog.Root, "..", "..", loaded.LegacySource);
        Assert.SkipUnless(File.Exists(source), $"{loaded.LegacySource} was deleted at its cutover; the catalog now stands alone.");

        var legacyTests = LegacyTestMethod().Matches(File.ReadAllText(source)).Select(m => m.Groups["name"].Value);

        loaded.Cases.Select(c => c.LegacyTest).ShouldBe(legacyTests, ignoreOrder: true);
    }

    [GeneratedRegex("^[A-Z]{2}-[0-9]{2}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\[(?:Fact|Theory)[^\]]*\]\s*public\s+(?:async\s+)?(?:void|Task)\s+(?<name>\w+)\s*\(")]
    private static partial Regex LegacyTestMethod();
}
