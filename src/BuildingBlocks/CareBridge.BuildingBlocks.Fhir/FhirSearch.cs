using System.Globalization;
using System.Text;
using CareBridge.BuildingBlocks.Api.Pagination;
using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Http;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// The search of the read-only export (#115): <c>GET [base]/{Type}?patient:identifier={case system}|{case id}</c>, the
/// resources of one case, in pages. The surface is deliberately small and the same for every exported type:
/// <list type="bullet">
/// <item><description><c>patient:identifier</c>, required, exactly once: R4's <c>patient</c> search parameter with the
/// <c>:identifier</c> modifier, whose value is <see cref="FhirConventions.CaseSystem"/>, <c>|</c> and a case id: the same
/// logical reference the resources carry (<see cref="FhirReferences.PatientOfCase"/>). One value, no comma list.</description></item>
/// <item><description><c>_count</c>: the page size, 1 to the REST API's maximum (100), default 25.</description></item>
/// <item><description><c>cursor</c>: the opaque keyset cursor of the REST API's pagination (API conventions, section 7),
/// which the <c>next</c> link of the searchset carries. A client follows the link; it never builds a cursor.</description></item>
/// <item><description><c>_format</c>: <c>json</c>, <c>application/json</c> or <c>application/fhir+json</c>, which change
/// nothing.</description></item>
/// </list>
/// Any other parameter, a modifier, a second value or a missing patient is a <c>400</c> <c>OperationOutcome</c>: the search
/// never widens silently to more than one case, as a server that ignored an unknown parameter would.
/// </summary>
public static class FhirSearch
{
    /// <summary>The search parameter of the patient, with its modifier.</summary>
    public const string PatientIdentifierParameter = "patient:identifier";

    /// <summary>The FHIR page-size parameter.</summary>
    public const string CountParameter = "_count";

    /// <summary>The cursor parameter of the next link.</summary>
    public const string CursorParameter = "cursor";

    /// <summary>The FHIR format parameter.</summary>
    public const string FormatParameter = "_format";

    private static readonly string[] JsonFormats = ["json", "application/json", FhirConventions.MediaType];

    /// <summary>Parses the query of a search.</summary>
    /// <param name="query">The request's query.</param>
    /// <returns>The search, or the issues that refuse it.</returns>
    public static FhirSearchParseResult Parse(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var issues = new List<OperationOutcome.IssueComponent>();
        Guid? caseId = null;
        int? count = null;
        string? cursor = null;
        var hasPatient = false;

        foreach (var (key, values) in query)
        {
            if (values.Count != 1)
            {
                issues.Add(OperationOutcomes.Error(IssueType.NotSupported, $"{Describe(key)} may be given once, with one value."));
                hasPatient |= key == PatientIdentifierParameter;
                continue;
            }

            var value = values[0] ?? string.Empty;
            switch (key)
            {
                case PatientIdentifierParameter:
                    hasPatient = true;
                    caseId = ParseCase(value, issues);
                    break;
                case CountParameter:
                    if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                    {
                        count = parsed;
                    }
                    else
                    {
                        issues.Add(OperationOutcomes.Error(IssueType.Invalid, "_count must be a whole number.", CountParameter));
                    }

                    break;
                case CursorParameter:
                    cursor = value;
                    break;
                case FormatParameter:
                    if (!JsonFormats.Contains(value, StringComparer.OrdinalIgnoreCase))
                    {
                        issues.Add(OperationOutcomes.Error(IssueType.NotSupported, "Only FHIR JSON is supported: _format=json.", FormatParameter));
                    }

                    break;
                default:
                    issues.Add(OperationOutcomes.Error(
                        IssueType.NotSupported,
                        $"{Describe(key)} is not supported. Search by {PatientIdentifierParameter}, with _count to page."));
                    break;
            }
        }

        if (!hasPatient)
        {
            issues.Add(OperationOutcomes.Error(
                IssueType.Required,
                $"Search by patient: {PatientIdentifierParameter}={FhirConventions.CaseSystem}|{{case id}}.",
                PatientIdentifierParameter));
        }

        return issues.Count > 0 || caseId is not { } id
            ? new FhirSearchParseResult(null, issues)
            : new FhirSearchParseResult(new FhirCaseSearch(id, count, cursor), []);
    }

    /// <summary>
    /// Runs a search page by page with the REST API's keyset pagination, and turns a refused page request (a page size out
    /// of range, a cursor that is not valid for this search) into a <c>400</c> on <c>_count</c> or <c>cursor</c>.
    /// </summary>
    /// <param name="search">The search.</param>
    /// <param name="page">Reads one page: the case, the cursor and the page size.</param>
    /// <returns>The page, or the issue that refuses the page request.</returns>
    public static async Task<(PagedResponse<Resource>? Page, OperationOutcome.IssueComponent? Issue)> RunAsync(
        FhirCaseSearch search,
        Func<Guid, string?, int?, Task<PagedResponse<Resource>>> page)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);

        try
        {
            return (await page(search.CaseId, search.Cursor, search.Count), null);
        }
        catch (InvalidPageRequestException invalid)
        {
            var parameter = invalid.ParameterName == CursorPaginator.CursorParameter ? CursorParameter : CountParameter;
            var message = parameter == CountParameter ? invalid.Message.Replace("page size", "_count", StringComparison.Ordinal) : invalid.Message;
            return (null, OperationOutcomes.Error(IssueType.Invalid, message, parameter));
        }
    }

    /// <summary>
    /// Builds the <c>searchset</c> Bundle of one page: an entry per resource (<c>search.mode</c> match), a <c>self</c> link
    /// and, when there is a next page, a <c>next</c> link with its cursor. The links and the entries' <c>fullUrl</c> are
    /// relative to the server's root (<c>/fhir/r4/...</c>), because the API answers behind the BFF, which serves the same
    /// paths: an absolute URL would name the API's internal address.
    /// </summary>
    /// <param name="type">The resource type searched.</param>
    /// <param name="search">The search.</param>
    /// <param name="page">The page.</param>
    /// <param name="now">The time of the search.</param>
    /// <returns>The Bundle.</returns>
    public static Bundle Searchset(string type, FhirCaseSearch search, PagedResponse<Resource> page, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);

        var bundle = new Bundle
        {
            Id = Guid.CreateVersion7(now).ToString("D"),
            Type = Bundle.BundleType.Searchset,
            Timestamp = now,
            Link = [new Bundle.LinkComponent { Relation = "self", Url = SearchUrl(type, search.CaseId, search.Count, search.Cursor) }],
            Entry =
            [
                .. page.Items.Select(resource => new Bundle.EntryComponent
                {
                    FullUrl = $"{FhirConventions.BasePath}/{resource.TypeName}/{resource.Id}",
                    Resource = resource,
                    Search = new Bundle.SearchComponent { Mode = Bundle.SearchEntryMode.Match },
                }),
            ],
        };

        if (page.NextCursor is { } next)
        {
            bundle.Link.Add(new Bundle.LinkComponent { Relation = "next", Url = SearchUrl(type, search.CaseId, search.Count, next) });
        }

        return bundle;
    }

    /// <summary>Returns the URL of a search, relative to the server's root.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="count">The page size, if the client chose one.</param>
    /// <param name="cursor">The cursor, if any.</param>
    /// <returns>The URL.</returns>
    public static string SearchUrl(string type, Guid caseId, int? count, string? cursor)
    {
        var url = new StringBuilder(FhirConventions.BasePath)
            .Append('/')
            .Append(type)
            .Append('?')
            .Append(PatientIdentifierParameter)
            .Append('=')
            .Append(Uri.EscapeDataString($"{FhirConventions.CaseSystem}|{FhirIds.Of(caseId)}"));
        if (count is { } size)
        {
            url.Append(CultureInfo.InvariantCulture, $"&{CountParameter}={size}");
        }

        if (cursor is not null)
        {
            url.Append('&').Append(CursorParameter).Append('=').Append(Uri.EscapeDataString(cursor));
        }

        return url.ToString();
    }

    private static Guid? ParseCase(string value, List<OperationOutcome.IssueComponent> issues)
    {
        var separator = value.IndexOf('|', StringComparison.Ordinal);
        if (separator < 0 || value.Contains(',', StringComparison.Ordinal) || value[..separator] != FhirConventions.CaseSystem)
        {
            issues.Add(OperationOutcomes.Error(
                IssueType.Invalid,
                $"{PatientIdentifierParameter} takes one identifier of the system {FhirConventions.CaseSystem}: the system, '|' and a case id.",
                PatientIdentifierParameter));
            return null;
        }

        if (!FhirIds.TryParse(value[(separator + 1)..], out var caseId))
        {
            issues.Add(OperationOutcomes.Error(IssueType.Invalid, "The case id must be a GUID.", PatientIdentifierParameter));
            return null;
        }

        return caseId;
    }

    /// <summary>Names a query parameter in a message without echoing a long or odd name the client sent.</summary>
    private static string Describe(string key) =>
        key.Length <= 64 && key.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or ':' or '-' or '.')
            ? $"The parameter {key}"
            : "A parameter";
}

/// <summary>A parsed search: the case and the page.</summary>
/// <param name="CaseId">The case whose resources are searched.</param>
/// <param name="Count">The page size, if the client chose one.</param>
/// <param name="Cursor">The cursor of the next page, if any.</param>
public sealed record FhirCaseSearch(Guid CaseId, int? Count, string? Cursor);

/// <summary>The outcome of <see cref="FhirSearch.Parse"/>.</summary>
/// <param name="Search">The search, when the query is valid.</param>
/// <param name="Issues">Why the query is refused; empty when it is valid.</param>
public sealed record FhirSearchParseResult(FhirCaseSearch? Search, IReadOnlyList<OperationOutcome.IssueComponent> Issues);
