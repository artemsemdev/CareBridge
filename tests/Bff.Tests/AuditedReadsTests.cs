using System.Text.Json;
using System.Text.RegularExpressions;
using CareBridge.Bff.AccessAudit;
using CareBridge.Bff.Proxy;

namespace Bff.Tests;

/// <summary>
/// The audited-route table (#85) against the context APIs' committed OpenAPI documents (contracts/openapi), both ways:
/// every audited route is a <c>GET</c> the API serves, and every <c>GET</c> that reads one case (a case id in its path,
/// or a <c>caseId</c> filter) is audited. A context that adds a case-scoped read fails here until the BFF audits it.
/// The FHIR searches (#115) are not in the OpenAPI documents: every exported type's search is audited, against
/// <see cref="FhirRoutes"/>.
/// </summary>
public sealed partial class AuditedReadsTests
{
    /// <summary>The audit API reads the audit log, not a patient record: its <c>caseId</c> filter is not an access.</summary>
    private static readonly string[] NotPatientRecords = ["audit"];

    [Fact]
    public void EveryAuditedRoute_IsAGetOfItsContextApi_WithTheCaseWhereTheTableSays()
    {
        var operations = AllGets().ToList();

        foreach (var route in RestRoutes)
        {
            var (context, apiPath) = ToApi(route.Template);
            var get = operations.FirstOrDefault(operation => operation.Context == context && Normalize(operation.Path) == Normalize(apiPath));
            get.ShouldNotBe(default, $"{route.Template} is not a GET of contracts/openapi/{context}.v1.json");
            if (route.Source == CaseIdSource.Query)
            {
                get.HasCaseIdQuery.ShouldBeTrue($"{route.Template} has no caseId query parameter");
            }
        }
    }

    [Fact]
    public void EveryCaseScopedRead_OfEveryContextApi_IsAudited()
    {
        var audited = RestRoutes.Select(route => ToApi(route.Template)).Select(api => (api.Context, Normalize(api.Path))).ToHashSet();

        var unaudited = CaseScopedReads()
            .Where(read => !audited.Contains((read.Context, Normalize(read.Path))))
            .Select(read => $"GET /api/{read.Context}{read.Path[4..]}")
            .ToList();

        unaudited.ShouldBeEmpty("a case-scoped read that AuditedReads.Routes does not audit (#85)");
        CaseScopedReads().Count().ShouldBe(RestRoutes.Count());
    }

    [Fact]
    public void TheTemplates_AreBffPaths_WithOneCasePlaceholderForAPathRoute()
    {
        foreach (var route in RestRoutes)
        {
            route.Template.ShouldStartWith("/api/");
            route.Template.ShouldNotContain("?");
            var placeholders = Regex.Count(route.Template, Regex.Escape(AuditedRoute.CaseIdPlaceholder));
            placeholders.ShouldBe(route.Source == CaseIdSource.Path ? 1 : 0, route.Template);
        }
    }

    [Fact]
    public void EveryExportedFhirType_IsAuditedOnItsSearch_ByThePatientOfTheCase()
    {
        var exported = FhirRoutes.All
            .Where(route => route.Path.EndsWith("/{**rest}", StringComparison.Ordinal))
            .Select(route => $"{FhirRoutes.Base}/{route.Path[..^"/{**rest}".Length]}")
            .ToList();

        exported.ShouldBe(["/fhir/r4/CarePlan", "/fhir/r4/Task", "/fhir/r4/Observation"]);
        AuditedReads.Routes.Where(route => route.Source == CaseIdSource.FhirPatient).Select(route => route.Template).ShouldBe(exported);
        AuditedReads.Routes.Where(route => route.Template.StartsWith(FhirRoutes.Base, StringComparison.Ordinal))
            .ShouldAllBe(route => route.Source == CaseIdSource.FhirPatient && !route.Template.Contains('{'));
    }

    private static IEnumerable<AuditedRoute> RestRoutes => AuditedReads.Routes.Where(route => route.Source != CaseIdSource.FhirPatient);

    private static IEnumerable<ApiGet> CaseScopedReads() =>
        AllGets().Where(get => !NotPatientRecords.Contains(get.Context) && (CasePathPattern().IsMatch(get.Path) || get.HasCaseIdQuery));

    private static IEnumerable<ApiGet> AllGets()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(RepositoryRoot(), "contracts", "openapi"), "*.v1.json").Order(StringComparer.Ordinal))
        {
            var context = Path.GetFileName(file)[..^".v1.json".Length];
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
            {
                if (!path.Value.TryGetProperty("get", out var get))
                {
                    continue;
                }

                var hasCaseIdQuery = get.TryGetProperty("parameters", out var parameters)
                    && parameters.EnumerateArray().Any(parameter =>
                        parameter.GetProperty("in").GetString() == "query" && parameter.GetProperty("name").GetString() == "caseId");
                yield return new ApiGet(context, path.Name, hasCaseIdQuery);
            }
        }
    }

    /// <summary>Turns a BFF template into its context and the API's path: <c>/api/monitoring/v1/x</c> is monitoring's <c>/api/v1/x</c>.</summary>
    private static (string Context, string Path) ToApi(string template)
    {
        var segments = template.TrimStart('/').Split('/', 3);
        return (segments[1], $"/api/{segments[2]}");
    }

    private static string Normalize(string path) => ParameterPattern().Replace(path, "{}");

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        return directory.ShouldNotBeNull().FullName;
    }

    [GeneratedRegex(@"/cases/\{[^}]+\}(/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex CasePathPattern();

    [GeneratedRegex(@"\{[^}]+\}", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterPattern();

    private readonly record struct ApiGet(string Context, string Path, bool HasCaseIdQuery);
}
