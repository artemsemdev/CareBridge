using System.Collections.Frozen;
using CareManagement.Api.Features.Fhir;
using Hl7.Fhir.Model;

namespace CareManagement.Api.Features.FhirIntake;

/// <summary>
/// The diagnoses FHIR intake accepts (ADR-022): the FHIR R4 <c>ValueSet</c> in <c>discharge-diagnoses.valueset.json</c>,
/// embedded in the assembly. It is a small curated subset of ICD-10-CM (public domain, US National Center for Health
/// Statistics) that reaches every care-plan template; a demonstration subset, not a clinical value set. Membership is an
/// exact match of system and code, as FHIR codes are case-sensitive: <c>I50.9</c>, not <c>i509</c>. The REST API's
/// <c>POST /api/v1/cases</c> checks the ICD-10-CM format only (CareManagement README, "Value objects").
/// </summary>
internal sealed class DischargeDiagnosisValueSet
{
    /// <summary>The name of the embedded resource.</summary>
    public const string ResourceName = "discharge-diagnoses.valueset.json";

    private readonly FrozenSet<(string System, string Code)> _codes;

    private DischargeDiagnosisValueSet(ValueSet valueSet)
    {
        ValueSet = valueSet;
        Url = valueSet.Url ?? throw new InvalidOperationException($"The value set {ResourceName} has no url.");
        Version = valueSet.Version ?? throw new InvalidOperationException($"The value set {ResourceName} has no version.");
        _codes = (valueSet.Compose?.Include ?? [])
            .Where(include => include.System is not null)
            .SelectMany(include => include.Concept
                .Where(concept => concept.Code is not null)
                .Select(concept => (include.System!, concept.Code!)))
            .ToFrozenSet();
    }

    /// <summary>Gets the value set as loaded.</summary>
    public ValueSet ValueSet { get; }

    /// <summary>Gets the canonical URL of the value set.</summary>
    public string Url { get; }

    /// <summary>Gets the version of the value set.</summary>
    public string Version { get; }

    /// <summary>Gets the codes, as system and code pairs.</summary>
    public IReadOnlyCollection<(string System, string Code)> Codes => _codes;

    /// <summary>Loads the embedded value set. Throws when it is missing or not a valid R4 <c>ValueSet</c>.</summary>
    /// <returns>The value set.</returns>
    public static DischargeDiagnosisValueSet Load()
    {
        using var stream = typeof(DischargeDiagnosisValueSet).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return new DischargeDiagnosisValueSet(FhirJson.Deserialize<ValueSet>(reader.ReadToEnd()));
    }

    /// <summary>Returns whether the value set contains a code of a code system.</summary>
    /// <param name="system">The code system.</param>
    /// <param name="code">The code.</param>
    /// <returns><see langword="true"/> for an exact match.</returns>
    public bool Contains(string? system, string? code) =>
        system is not null && code is not null && _codes.Contains((system, code));
}
