using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Utility;
using Microsoft.Net.Http.Headers;

namespace CareManagement.Api.Features.Fhir;

/// <summary>
/// FHIR JSON in and out, with the Firely SDK (ADR-022). Reading uses the SDK's strict deserializer, which is also the
/// facade's R4 structure check: JSON syntax, the resource and element names of R4, element types, primitive formats
/// (dates, URIs, ids), the codes of FHIR's own required bindings (a status, a bundle type) and the cardinality of the R4
/// model. Profile validation against StructureDefinitions and a terminology server is out of scope; the facade's own
/// rules, such as the ICD-10-CM value set, run after it.
/// </summary>
internal static class FhirJson
{
    private static readonly FhirJsonDeserializer Deserializer = new(new DeserializerSettings().UsingMode(DeserializationMode.Strict));

    private static readonly FhirJsonSerializer Serializer = new();

    /// <summary>Returns whether a request's <c>Content-Type</c> is FHIR JSON or plain JSON, with any parameters.</summary>
    /// <param name="contentType">The header value.</param>
    /// <returns><see langword="true"/> for <c>application/fhir+json</c> and <c>application/json</c>.</returns>
    public static bool IsJsonContentType(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed)
        && (parsed.MediaType.Equals(FhirConventions.MediaType, StringComparison.OrdinalIgnoreCase)
            || parsed.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads one resource of R4 from UTF-8 JSON.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The resource, or the issues that make it invalid R4.</returns>
    public static FhirReadResult Read(ReadOnlySpan<byte> json)
    {
        // A syntax check first: the deserializer throws on broken JSON or a root that is not an object, rather than
        // reporting an issue.
        try
        {
            using var document = JsonDocument.Parse(json.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return FhirReadResult.Invalid(OperationOutcomes.Error(
                    OperationOutcome.IssueType.Structure, "The body must be a JSON object: one FHIR resource."));
            }
        }
        catch (JsonException)
        {
            return FhirReadResult.Invalid(OperationOutcomes.Error(OperationOutcome.IssueType.Structure, "The body is not valid JSON."));
        }

        var reader = new Utf8JsonReader(json);
        try
        {
            return Deserializer.TryDeserializeResource(ref reader, out var resource, out var issues)
                ? FhirReadResult.Valid(resource)
                : FhirReadResult.Invalid([.. OperationOutcomes.FromFirely(issues)]);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return FhirReadResult.Invalid(OperationOutcomes.Error(
                OperationOutcome.IssueType.Structure, "The body is not a FHIR R4 resource in JSON."));
        }
    }

    /// <summary>Reads one resource from FHIR JSON text, for the facade's own embedded resources (the value set).</summary>
    /// <typeparam name="TResource">The resource type.</typeparam>
    /// <param name="json">The JSON.</param>
    /// <returns>The resource.</returns>
    /// <exception cref="DeserializationFailedException">The JSON is not valid R4.</exception>
    public static TResource Deserialize<TResource>(string json)
        where TResource : Resource =>
        Deserializer.Deserialize<TResource>(json);

    /// <summary>Writes a resource as FHIR JSON.</summary>
    /// <param name="resource">The resource.</param>
    /// <param name="pretty">Whether to indent it.</param>
    /// <returns>The UTF-8 JSON.</returns>
    public static byte[] Serialize(Resource resource, bool pretty = false) => Serializer.SerializeToBytes(resource, pretty);

    /// <summary>Writes a resource as FHIR JSON text.</summary>
    /// <param name="resource">The resource.</param>
    /// <param name="pretty">Whether to indent it.</param>
    /// <returns>The JSON.</returns>
    public static string SerializeToString(Resource resource, bool pretty = false) => Serializer.SerializeToString(resource, pretty);
}

/// <summary>The outcome of <see cref="FhirJson.Read"/>: a resource, or the issues that make the body invalid R4.</summary>
/// <param name="Resource">The resource, when the body is valid.</param>
/// <param name="Issues">The issues; empty when the body is valid.</param>
internal sealed record FhirReadResult(Resource? Resource, IReadOnlyList<OperationOutcome.IssueComponent> Issues)
{
    /// <summary>A valid resource.</summary>
    /// <param name="resource">The resource.</param>
    /// <returns>The result.</returns>
    public static FhirReadResult Valid(Resource resource) => new(resource, []);

    /// <summary>An invalid body.</summary>
    /// <param name="issues">Why.</param>
    /// <returns>The result.</returns>
    public static FhirReadResult Invalid(params IReadOnlyList<OperationOutcome.IssueComponent> issues) => new(null, issues);
}

/// <summary>The Firely exception types whose location and issue type the facade reports.</summary>
internal static class FirelyIssues
{
    /// <summary>Gets the FHIRPath-like location and the issue type of a Firely parsing or validation issue.</summary>
    /// <param name="exception">The issue.</param>
    /// <returns>The location, if known, and the issue type.</returns>
    public static (string? Path, OperationOutcome.IssueType Type) Describe(CodedException exception) => exception switch
    {
        Hl7.Fhir.Validation.CodedValidationException validation => (validation.InstancePath, validation.IssueType),
        FhirJsonException json => (json.InstancePath, json.IssueType),
        _ => (null, OperationOutcome.IssueType.Structure),
    };
}
