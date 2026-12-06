namespace CareManagement.Api.Features.Fhir;

/// <summary>
/// The fixed names of the FHIR R4 facade (ADR-022): its base path, media type and the canonical URLs CareBridge defines.
/// The canonical URLs live under <c>https://carebridge.example/fhir</c>, a reserved example domain (RFC 2606): they name
/// things, nothing is served there.
/// </summary>
internal static class FhirConventions
{
    /// <summary>The base path of the facade, <c>[base]</c> in the FHIR specification. The BFF routes it unchanged.</summary>
    public const string BasePath = "/fhir/r4";

    /// <summary>The FHIR JSON media type.</summary>
    public const string MediaType = "application/fhir+json";

    /// <summary>The <c>Content-Type</c> of every facade response, errors included.</summary>
    public const string ContentType = "application/fhir+json; charset=utf-8";

    /// <summary>The largest request body the facade reads, in bytes (1 MiB, the BFF's own limit).</summary>
    public const int MaxRequestBodyBytes = 1024 * 1024;

    /// <summary>The root of the canonical URLs CareBridge defines.</summary>
    public const string CanonicalBase = "https://carebridge.example/fhir";

    /// <summary>
    /// The identifier system of the synthetic patient reference (<c>PT-</c> and 6 to 10 digits, ADR-010): the only patient
    /// data intake keeps.
    /// </summary>
    public const string PatientRefSystem = CanonicalBase + "/sid/patient-ref";

    /// <summary>The extension on an error <c>OperationOutcome</c> that carries the W3C trace id of the request.</summary>
    public const string TraceIdExtension = CanonicalBase + "/StructureDefinition/trace-id";

    /// <summary>The code system of ICD-10-CM in FHIR.</summary>
    public const string Icd10CmSystem = "http://hl7.org/fhir/sid/icd-10-cm";
}
