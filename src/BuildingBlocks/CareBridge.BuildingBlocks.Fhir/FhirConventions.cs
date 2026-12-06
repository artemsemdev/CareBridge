namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// The fixed names of the FHIR R4 facade (ADR-022): its base path, media type, the canonical URLs CareBridge defines and
/// the standard code systems the facade uses. The canonical URLs live under <c>https://carebridge.example/fhir</c>, a
/// reserved example domain (RFC 2606): they name things, nothing is served there.
/// </summary>
public static class FhirConventions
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
    /// data intake keeps. Only care-management knows it, and only to readers with <c>cases.read</c>.
    /// </summary>
    public const string PatientRefSystem = CanonicalBase + "/sid/patient-ref";

    /// <summary>
    /// The identifier system of a CareBridge case id. The exported resources (#115) name their patient as the patient of a
    /// case, a logical reference with this system and the case id, because the case is the one key every context shares:
    /// monitoring and coordination never learn the patient reference (their events carry none), and reading it needs
    /// <c>cases.read</c>. The search parameter <c>patient:identifier</c> takes the same system and value.
    /// </summary>
    public const string CaseSystem = CanonicalBase + "/sid/case";

    /// <summary>The identifier system of a CareBridge user: the subject (<c>sub</c>) of the user's token.</summary>
    public const string UserSystem = CanonicalBase + "/sid/user";

    /// <summary>The extension on an error <c>OperationOutcome</c> that carries the W3C trace id of the request.</summary>
    public const string TraceIdExtension = CanonicalBase + "/StructureDefinition/trace-id";

    /// <summary>The code system of ICD-10-CM in FHIR.</summary>
    public const string Icd10CmSystem = "http://hl7.org/fhir/sid/icd-10-cm";

    /// <summary>The code system of LOINC in FHIR.</summary>
    public const string LoincSystem = "http://loinc.org";

    /// <summary>The code system of UCUM units in FHIR.</summary>
    public const string UcumSystem = "http://unitsofmeasure.org";

    /// <summary>Returns the canonical URL of a code system CareBridge defines, <c>{CanonicalBase}/CodeSystem/{name}</c>.</summary>
    /// <param name="name">The code system's name in kebab case, for example <c>task-type</c>.</param>
    /// <returns>The URL.</returns>
    public static string CodeSystem(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return $"{CanonicalBase}/CodeSystem/{name}";
    }
}
