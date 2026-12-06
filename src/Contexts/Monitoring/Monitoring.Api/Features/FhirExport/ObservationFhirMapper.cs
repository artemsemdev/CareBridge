using System.Diagnostics;
using CareBridge.BuildingBlocks.Fhir;
using Hl7.Fhir.Model;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Observations;
using Observation = Hl7.Fhir.Model.Observation;

namespace Monitoring.Api.Features.FhirExport;

/// <summary>
/// Maps a reading, as the REST API represents it (<see cref="ObservationResponse"/>), to an R4 <c>Observation</c> (#115):
/// status <c>final</c> (a reading never changes), the category <c>vital-signs</c> (<c>laboratory</c> for blood glucose),
/// the LOINC code with its display (pulse oximetry adds LOINC 2708-6, as FHIR's pulse-oximetry profile codes it), the
/// value as a UCUM <c>valueQuantity</c>, the effective time, the time monitoring recorded it as <c>issued</c>, and the
/// source (device or manual entry) as <c>method</c>. <c>subject</c> is the patient of the case
/// (<see cref="FhirReferences.PatientOfCase"/>): monitoring knows a reading's case, never its patient.
/// </summary>
internal static class ObservationFhirMapper
{
    /// <summary>R4's observation category code system.</summary>
    public const string CategorySystem = "http://terminology.hl7.org/CodeSystem/observation-category";

    /// <summary>The LOINC code that FHIR's pulse-oximetry profile adds to 59408-5: oxygen saturation in arterial blood.</summary>
    public const string ArterialOxygenSaturationCode = "2708-6";

    /// <summary>The code system of where a reading came from: device or manual.</summary>
    public static readonly string SourceSystem = FhirConventions.CodeSystem("observation-source");

    /// <summary>Maps a reading.</summary>
    /// <param name="observation">The reading.</param>
    /// <returns>The R4 resource.</returns>
    public static Observation Map(ObservationResponse observation)
    {
        ArgumentNullException.ThrowIfNull(observation);

        var code = FhirCodes.Concept(FhirConventions.LoincSystem, observation.Code, observation.Display);
        if (observation.Code == ObservationType.OxygenSaturation.Code)
        {
            code.Coding.Add(new Coding(FhirConventions.LoincSystem, ArterialOxygenSaturationCode, "Oxygen saturation in Arterial blood"));
        }

        return new Observation
        {
            Id = FhirIds.Of(observation.Id),
            Status = ObservationStatus.Final,
            Category = [CategoryOf(observation.Code)],
            Code = code,
            Subject = FhirReferences.PatientOfCase(observation.CaseId),
            Effective = new FhirDateTime(observation.EffectiveAt),
            Issued = observation.RecordedAt,
            Value = new Quantity
            {
                Value = observation.Value,
                Unit = observation.Unit,
                System = FhirConventions.UcumSystem,
                Code = observation.Unit,
            },
            Method = SourceOf(observation.Source),
        };
    }

    /// <summary>The category of a LOINC code: <c>laboratory</c> for blood glucose, <c>vital-signs</c> for the rest.</summary>
    /// <param name="code">The LOINC code.</param>
    /// <returns>The category.</returns>
    public static CodeableConcept CategoryOf(string code) => code == ObservationType.BloodGlucose.Code
        ? FhirCodes.Concept(CategorySystem, "laboratory", "Laboratory")
        : FhirCodes.Concept(CategorySystem, "vital-signs", "Vital Signs");

    private static CodeableConcept SourceOf(ObservationSource source) => source switch
    {
        ObservationSource.Device => FhirCodes.Concept(SourceSystem, "device", "Sent by a remote-monitoring device"),
        ObservationSource.Manual => FhirCodes.Concept(SourceSystem, "manual", "Entered by a coordinator or clinician"),
        _ => throw new UnreachableException($"Unknown observation source {source}."),
    };
}
