using Hl7.Fhir.Model;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>Coded values of the exported resources (#115).</summary>
public static class FhirCodes
{
    /// <summary>
    /// A <c>CodeableConcept</c> of one coding with its display. (The SDK's three-argument <c>CodeableConcept</c>
    /// constructor sets <c>text</c>, not the coding's <c>display</c>.)
    /// </summary>
    /// <param name="system">The code system.</param>
    /// <param name="code">The code.</param>
    /// <param name="display">The code's display in the code system.</param>
    /// <returns>The concept.</returns>
    public static CodeableConcept Concept(string system, string code, string display) =>
        new() { Coding = [new Coding(system, code, display)] };
}
