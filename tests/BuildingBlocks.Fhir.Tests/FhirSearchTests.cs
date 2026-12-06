using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.Fhir.Validation;
using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace BuildingBlocks.Fhir.Tests;

/// <summary>The export's search (#115): what it accepts, what it refuses, and the searchset Bundle it answers with.</summary>
public sealed class FhirSearchTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static readonly string Patient = Uri.EscapeDataString($"{FhirConventions.CaseSystem}|{CaseId}");

    [Fact]
    public void ASearchByThePatientOfACase_IsParsed_WithItsPageSizeAndCursor()
    {
        var parsed = FhirSearch.Parse(Query($"patient:identifier={Patient}&_count=10&cursor=abc&_format=json"));

        parsed.Issues.ShouldBeEmpty();
        parsed.Search.ShouldBe(new FhirCaseSearch(CaseId, 10, "abc"));
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("_count=10", "required")]
    [InlineData("patient=Patient/123", "not-supported")]
    [InlineData("patient:identifier=PT-900001", "invalid")]
    [InlineData("patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fpatient-ref%7CPT-900001", "invalid")]
    [InlineData("patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7Cnot-a-guid", "invalid")]
    [InlineData("patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C00000000-0000-0000-0000-000000000000", "invalid")]
    [InlineData("patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C0190d000-0000-7000-8000-000000900001,https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C0190d000-0000-7000-8000-000000900002", "invalid")]
    public void ASearchWithoutOneCase_IsRefused(string query, string code)
    {
        var parsed = FhirSearch.Parse(Query(query));

        parsed.Search.ShouldBeNull();
        parsed.Issues.Select(issue => issue.Code?.ToString()).ShouldContain(code switch
        {
            "required" => nameof(OperationOutcome.IssueType.Required),
            "invalid" => nameof(OperationOutcome.IssueType.Invalid),
            _ => nameof(OperationOutcome.IssueType.NotSupported),
        });
    }

    [Theory]
    [InlineData("&patient:identifier=x")]
    [InlineData("&status=active")]
    [InlineData("&_sort=date")]
    [InlineData("&_count=ten")]
    [InlineData("&_format=xml")]
    [InlineData("&cursor=a&cursor=b")]
    public void AnyOtherParameterOrASecondValue_IsRefused_RatherThanIgnored(string extra)
    {
        var parsed = FhirSearch.Parse(Query($"patient:identifier={Patient}{extra}"));

        parsed.Search.ShouldBeNull();
        parsed.Issues.ShouldNotBeEmpty();
    }

    [Fact]
    public void TheIssues_DoNotEchoTheValuesSent()
    {
        var parsed = FhirSearch.Parse(Query("patient:identifier=PT-424242&given=Jane&x%3Cscript%3E=1"));

        var text = string.Join(" ", parsed.Issues.Select(issue => issue.Diagnostics + " " + string.Join(",", issue.Expression)));
        text.ShouldNotContain("PT-424242");
        text.ShouldNotContain("Jane");
        text.ShouldNotContain("<script>");
        text.ShouldContain("The parameter given is not supported");
    }

    [Theory]
    [InlineData(CursorPaginator.PageSizeParameter, "_count")]
    [InlineData(CursorPaginator.CursorParameter, "cursor")]
    public async System.Threading.Tasks.Task ARefusedPageRequest_IsA400Issue_OnTheFhirParameter(string parameter, string expression)
    {
        var (page, issue) = await FhirSearch.RunAsync(
            new FhirCaseSearch(CaseId, 500, null),
            (_, _, _) => throw new InvalidPageRequestException(parameter, "The page size must be between 1 and 100."));

        page.ShouldBeNull();
        issue.ShouldNotBeNull().Code.ShouldBe(OperationOutcome.IssueType.Invalid);
        issue.Expression.ShouldBe([expression]);
    }

    [Fact]
    public void TheSearchset_HasAnEntryPerResource_ASelfLink_AndANextLinkWithTheCursor()
    {
        var observation = Observation();
        var search = new FhirCaseSearch(CaseId, 1, null);

        var bundle = FhirSearch.Searchset("Observation", search, new PagedResponse<Resource>([observation], "next-cursor", true), DateTimeOffset.UnixEpoch);

        bundle.Type.ShouldBe(Bundle.BundleType.Searchset);
        var entry = bundle.Entry.ShouldHaveSingleItem();
        entry.FullUrl.ShouldBe($"/fhir/r4/Observation/{observation.Id}");
        entry.Search.ShouldNotBeNull().Mode.ShouldBe(Bundle.SearchEntryMode.Match);
        bundle.Link.Select(link => (link.Relation, link.Url)).ShouldBe(
        [
            ("self", $"/fhir/r4/Observation?patient:identifier={Patient}&_count=1"),
            ("next", $"/fhir/r4/Observation?patient:identifier={Patient}&_count=1&cursor=next-cursor"),
        ]);

        // The next link is a search the facade accepts.
        var next = new Uri("https://bff.example" + bundle.Link[1].Url);
        FhirSearch.Parse(Query(next.Query.TrimStart('?'))).Search.ShouldBe(new FhirCaseSearch(CaseId, 1, "next-cursor"));
    }

    [Fact]
    public void TheLastPage_HasNoNextLink_AndAnEmptyPage_NoEntries()
    {
        var bundle = FhirSearch.Searchset("Task", new FhirCaseSearch(CaseId, null, "c"), new PagedResponse<Resource>([], null, false), DateTimeOffset.UnixEpoch);

        bundle.Entry.ShouldBeEmpty();
        bundle.Link.ShouldHaveSingleItem().Relation.ShouldBe("self");
        bundle.Link[0].Url.ShouldBe($"/fhir/r4/Task?patient:identifier={Patient}&cursor=c");
    }

    [Fact]
    public void TheSearchset_ValidatesAgainstR4()
    {
        var bundle = FhirSearch.Searchset(
            "Observation",
            new FhirCaseSearch(CaseId, 2, null),
            new PagedResponse<Resource>([Observation(), Observation()], "next", true),
            DateTimeOffset.Parse("2026-12-06T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

        R4Validator.ShouldBeValidR4(bundle);
    }

    private static Observation Observation() => new()
    {
        Id = FhirIds.Of(Guid.CreateVersion7()),
        Status = ObservationStatus.Final,
        Code = FhirCodes.Concept(FhirConventions.LoincSystem, "8867-4", "Heart rate"),
        Subject = FhirReferences.PatientOfCase(CaseId),
        Effective = new FhirDateTime("2026-12-06T09:00:00Z"),
        Value = new Quantity { Value = 72, Unit = "/min", System = FhirConventions.UcumSystem, Code = "/min" },
    };

    private static QueryCollection Query(string query) => new(QueryHelpers.ParseQuery(query));
}
