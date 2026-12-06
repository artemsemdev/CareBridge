using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.AccessAudit;

/// <summary>Where an audited route carries the case it reads.</summary>
internal enum CaseIdSource
{
    /// <summary>A path segment, <c>{caseId}</c> in the template.</summary>
    Path,

    /// <summary>The <c>caseId</c> query parameter of a list filtered to one case.</summary>
    Query,

    /// <summary>
    /// The <c>patient:identifier</c> parameter of a FHIR search (#115): <c>{case system}|{caseId}</c>, the patient of a case.
    /// </summary>
    FhirPatient,
}

/// <summary>An audited case-scoped read: a <c>GET</c> route of the BFF and where its case id is.</summary>
/// <param name="Template">The route as the browser calls it, with <c>{caseId}</c> for the case's path segment.</param>
/// <param name="Source">Where the case id is.</param>
internal sealed record AuditedRoute(string Template, CaseIdSource Source)
{
    /// <summary>The placeholder of the case id in <see cref="Template"/>.</summary>
    public const string CaseIdPlaceholder = "{caseId}";

    /// <summary>The query parameter of a list filtered to one case.</summary>
    public const string CaseIdQueryParameter = "caseId";

    /// <summary>The search parameter of a FHIR search by the patient of a case (#115).</summary>
    public const string FhirPatientParameter = "patient:identifier";

    /// <summary>
    /// Gets the route key the event carries: the template, and for a filtered list the filter, <c>?caseId={caseId}</c>,
    /// or for a FHIR search <c>?patient:identifier={caseId}</c>. Never the request's own path or query.
    /// </summary>
    public string RouteKey => Source switch
    {
        CaseIdSource.Query => $"{Template}?{CaseIdQueryParameter}={CaseIdPlaceholder}",
        CaseIdSource.FhirPatient => $"{Template}?{FhirPatientParameter}={CaseIdPlaceholder}",
        _ => Template,
    };

    /// <summary>Gets the template's segments.</summary>
    public string[] Segments { get; } = Template.Split('/', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>A read that matched an audited route: the route's key and the case ids it read.</summary>
/// <param name="Route">The route.</param>
/// <param name="CaseIds">The cases: one, or for a list filtered on more than one <c>caseId</c>, each distinct one.</param>
internal sealed record AuditedRead(AuditedRoute Route, IReadOnlyList<Guid> CaseIds);

/// <summary>
/// The case-scoped reads the BFF audits (#85): every <c>GET</c> of a context API that returns a patient's case data for
/// one case, named by the case id in its path or in its <c>caseId</c> filter, and every FHIR search of an exported type
/// (#115), named by the case in its <c>patient:identifier</c>. <c>tests/Bff.Tests</c> checks the REST rows against the
/// committed OpenAPI documents in both directions: every route here exists, and every <c>GET</c> of a context with a case
/// in its path or a <c>caseId</c> filter is here, so a new case-scoped read cannot go unaudited. It checks the FHIR rows
/// against <see cref="Proxy.FhirRoutes"/>: every exported type's search is here.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not audited:</b> lists without a case (the case list, the work queue, the alert list: they show many patients'
/// summaries and are not audited per item); reads of one item by its own id (a task, an alert, an observation, and the FHIR
/// reads <c>CarePlan/{id}</c>, <c>Task/{id}</c> and <c>Observation/{id}</c>), whose case the BFF does not know without
/// reading the response; the audit API itself (its records hold ids and codes, and Ava's
/// reads of them are not reads of a patient record); writes, which the contexts' own integration events audit.
/// </para>
/// <para>
/// <b>Matching</b> follows ASP.NET Core routing, which the context APIs use, so a read cannot avoid the audit by its
/// spelling: literal segments are compared ignoring case, empty segments (<c>//</c>, a trailing <c>/</c>) are skipped, the
/// path is already percent-decoded, and the case id is whatever <see cref="Guid.TryParse(string?, out Guid)"/> accepts,
/// as the APIs' <c>{id:guid}</c> constraints do.
/// </para>
/// </remarks>
internal static class AuditedReads
{
    /// <summary>Gets the audited routes.</summary>
    public static IReadOnlyList<AuditedRoute> Routes { get; } =
    [
        new("/api/care-management/v1/cases/{caseId}", CaseIdSource.Path),
        new("/api/care-management/v1/cases/{caseId}/care-plan", CaseIdSource.Path),
        new("/api/monitoring/v1/cases/{caseId}/observations", CaseIdSource.Path),
        new("/api/monitoring/v1/alerts", CaseIdSource.Query),
        new("/api/monitoring/v1/alerts:summarize", CaseIdSource.Query),
        new("/api/coordination/v1/tasks", CaseIdSource.Query),
        new("/api/coordination/v1/tasks:summarize", CaseIdSource.Query),
        new("/api/coordination/v1/appointments", CaseIdSource.Query),
        new("/api/insights/v1/insights/cases/{caseId}/timeline", CaseIdSource.Path),
        new("/fhir/r4/CarePlan", CaseIdSource.FhirPatient),
        new("/fhir/r4/Task", CaseIdSource.FhirPatient),
        new("/fhir/r4/Observation", CaseIdSource.FhirPatient),
    ];

    /// <summary>Matches a request against the audited routes.</summary>
    /// <param name="request">The request.</param>
    /// <param name="read">The matched route and its case ids.</param>
    /// <returns><see langword="true"/> for a <c>GET</c> of an audited route that names at least one case.</returns>
    public static bool TryMatch(HttpRequest request, [NotNullWhen(true)] out AuditedRead? read)
    {
        ArgumentNullException.ThrowIfNull(request);
        read = null;

        if (!HttpMethods.IsGet(request.Method) || request.Path.Value is not { } path)
        {
            return false;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var route in Routes)
        {
            if (TryMatch(route, segments, request.Query) is { Count: > 0 } caseIds)
            {
                read = new AuditedRead(route, caseIds);
                return true;
            }
        }

        return false;
    }

    private static List<Guid>? TryMatch(AuditedRoute route, string[] segments, IQueryCollection query)
    {
        if (segments.Length != route.Segments.Length)
        {
            return null;
        }

        Guid? pathCaseId = null;
        for (var index = 0; index < segments.Length; index++)
        {
            var expected = route.Segments[index];
            if (expected == AuditedRoute.CaseIdPlaceholder)
            {
                if (!Guid.TryParse(segments[index], out var caseId) || caseId == Guid.Empty)
                {
                    return null;
                }

                pathCaseId = caseId;
            }
            else if (!string.Equals(expected, segments[index], StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        if (route.Source == CaseIdSource.Path)
        {
            return pathCaseId is { } id ? [id] : null;
        }

        // IQueryCollection's keys ignore case, as the APIs' query binding does. An unparseable value is answered 400 by
        // the API, so it reads nothing.
        var caseIds = new List<Guid>();
        var parameter = route.Source == CaseIdSource.FhirPatient ? AuditedRoute.FhirPatientParameter : AuditedRoute.CaseIdQueryParameter;
        foreach (var value in query[parameter])
        {
            // A FHIR search names the case as an identifier, '{system}|{case id}'; the API refuses any other system with 400.
            var text = route.Source == CaseIdSource.FhirPatient && value is not null ? value[(value.LastIndexOf('|') + 1)..] : value;
            if (Guid.TryParse(text, out var caseId) && caseId != Guid.Empty && !caseIds.Contains(caseId))
            {
                caseIds.Add(caseId);
            }
        }

        return caseIds;
    }
}
