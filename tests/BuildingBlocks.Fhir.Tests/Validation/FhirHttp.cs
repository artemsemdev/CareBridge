using System.Net;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Fhir;

namespace CareBridge.Fhir.Validation;

/// <summary>
/// Assertions on the export's HTTP responses (#115), shared by the API test projects of care-management, coordination and
/// monitoring (linked as Fhir/FhirHttp.cs): an exported resource or searchset is FHIR JSON that is valid R4, and an error
/// is an <c>OperationOutcome</c> with the trace id.
/// </summary>
internal static class FhirHttp
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>The URL of a search for the resources of a case's patient.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="extra">More query parameters, for example <c>_count=2</c>.</param>
    /// <returns>The relative URL.</returns>
    public static Uri SearchUri(string type, Guid caseId, string? extra = null) => new(
        $"{FhirConventions.BasePath}/{type}?{FhirSearch.PatientIdentifierParameter}={Uri.EscapeDataString($"{FhirConventions.CaseSystem}|{caseId}")}"
        + (extra is null ? string.Empty : "&" + extra),
        UriKind.Relative);

    /// <summary>Asserts a <c>200</c> with one resource of the type in FHIR JSON that is valid R4.</summary>
    /// <param name="response">The response.</param>
    /// <param name="resourceType">The expected resource type.</param>
    /// <returns>The resource and its raw JSON.</returns>
    public static async Task<(JsonNode Resource, string Json)> ShouldBeResourceAsync(HttpResponseMessage response, string resourceType)
    {
        ArgumentNullException.ThrowIfNull(response);

        var json = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        var resource = JsonNode.Parse(json).ShouldNotBeNull();
        resource["resourceType"]!.GetValue<string>().ShouldBe(resourceType);
        R4Validator.ShouldBeValidR4(json);
        return (resource, json);
    }

    /// <summary>Asserts a searchset <c>Bundle</c> that is valid R4, of resources of one type.</summary>
    /// <param name="response">The response.</param>
    /// <param name="resourceType">The type of the entries.</param>
    /// <returns>The entries' resources, the <c>next</c> link if any, and the raw JSON.</returns>
    public static async Task<(IReadOnlyList<JsonNode> Resources, Uri? Next, string Json)> ShouldBeSearchsetAsync(
        HttpResponseMessage response,
        string resourceType)
    {
        var (bundle, json) = await ShouldBeResourceAsync(response, "Bundle");
        bundle["type"]!.GetValue<string>().ShouldBe("searchset");
        var resources = (bundle["entry"]?.AsArray() ?? []).Select(entry =>
        {
            var resource = entry!["resource"].ShouldNotBeNull();
            resource["resourceType"]!.GetValue<string>().ShouldBe(resourceType);
            entry["fullUrl"]!.GetValue<string>().ShouldBe($"{FhirConventions.BasePath}/{resourceType}/{resource["id"]!.GetValue<string>()}");
            entry["search"]!["mode"]!.GetValue<string>().ShouldBe("match");
            return resource;
        }).ToList();
        var next = bundle["link"]!.AsArray()
            .Where(link => link!["relation"]!.GetValue<string>() == "next")
            .Select(link => new Uri(link!["url"]!.GetValue<string>(), UriKind.Relative))
            .SingleOrDefault();
        return (resources, next, json);
    }

    /// <summary>Asserts an error <c>OperationOutcome</c>: the status, FHIR JSON, the first issue's type and the trace id.</summary>
    /// <param name="response">The response.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="code">The expected issue type of the first issue.</param>
    /// <returns>The outcome.</returns>
    public static async Task<JsonNode> ShouldBeOutcomeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        ArgumentNullException.ThrowIfNull(response);

        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, raw);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        var outcome = JsonNode.Parse(raw).ShouldNotBeNull();
        outcome["resourceType"]!.GetValue<string>().ShouldBe("OperationOutcome");
        var issue = outcome["issue"]![0]!;
        issue["severity"]!.GetValue<string>().ShouldBe("error");
        issue["code"]!.GetValue<string>().ShouldBe(code);
        var extension = outcome["extension"]!.AsArray().ShouldHaveSingleItem()!;
        extension["url"]!.GetValue<string>().ShouldBe(FhirConventions.TraceIdExtension);
        R4Validator.ShouldBeValidR4(raw);
        return outcome;
    }

    /// <summary>The case id in a resource's patient reference, which must be the logical reference by the case identifier.</summary>
    /// <param name="reference">The reference: <c>subject</c> or <c>for</c>.</param>
    /// <returns>The case id.</returns>
    public static Guid CaseOf(JsonNode? reference)
    {
        reference.ShouldNotBeNull();
        reference["type"]!.GetValue<string>().ShouldBe("Patient");
        reference["reference"].ShouldBeNull();
        reference["identifier"]!["system"]!.GetValue<string>().ShouldBe(FhirConventions.CaseSystem);
        return Guid.Parse(reference["identifier"]!["value"]!.GetValue<string>());
    }
}
