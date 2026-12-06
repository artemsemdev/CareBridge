using CareBridge.BuildingBlocks.Security;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// A resource type of the read-only FHIR export (#115, ADR-022): which context serves it, the permission its reads need
/// (the permission of the context's REST reads of the same data, ADR-018 §4) and the standard search parameter
/// <c>patient</c> it supports.
/// </summary>
/// <param name="Type">The FHIR resource type, for example <c>Task</c>.</param>
/// <param name="Context">The context that serves it, as in the BFF's <c>Bff:Contexts</c> and <c>FhirRoutes</c>.</param>
/// <param name="Permission">The permission of the read and the search.</param>
/// <param name="PatientSearchParameter">The canonical URL of R4's <c>patient</c> search parameter for the type.</param>
/// <param name="Documentation">What the export holds, for the CapabilityStatement.</param>
public sealed record FhirExportResource(
    string Type,
    string Context,
    string Permission,
    string PatientSearchParameter,
    string Documentation);

/// <summary>
/// The resource types the FHIR base exports, read-only (#115). Each context serves its own type at <c>/fhir/r4/{Type}</c>
/// (<see cref="FhirExportEndpoints.MapFhirExport{TSource}"/>), the BFF routes each type to that context, and
/// care-management's CapabilityStatement, the statement of the whole base, lists them all from this table. Each context's
/// authorization-matrix test pins the permission its endpoints require, so the statement and the endpoints agree.
/// </summary>
public static class FhirExports
{
    /// <summary>The definition of <c>patient</c> for CarePlan and Observation (R4's <c>clinical-patient</c>).</summary>
    public const string ClinicalPatientSearchParameter = "http://hl7.org/fhir/SearchParameter/clinical-patient";

    /// <summary>The definition of <c>patient</c> for Task.</summary>
    public const string TaskPatientSearchParameter = "http://hl7.org/fhir/SearchParameter/Task-patient";

    /// <summary>Gets the care plans of care-management: one per case, its milestones as activities.</summary>
    public static FhirExportResource CarePlan { get; } = new(
        "CarePlan",
        "care-management",
        Permissions.CarePlans.Read,
        ClinicalPatientSearchParameter,
        "A case's care plan from care-management, read-only: its template, status and period, and each milestone as an "
        + "activity with its due date and status. Reads and searches need careplans.read.");

    /// <summary>Gets the tasks of coordination's work queue.</summary>
    public static FhirExportResource Task { get; } = new(
        "Task",
        "coordination",
        Permissions.Coordination.Read,
        TaskPatientSearchParameter,
        "A coordination task, read-only: why it exists, its status, priority, due date and assignee. Reads and searches "
        + "need coordination.read.");

    /// <summary>Gets the readings of monitoring.</summary>
    public static FhirExportResource Observation { get; } = new(
        "Observation",
        "monitoring",
        Permissions.Observations.Read,
        ClinicalPatientSearchParameter,
        "A reading from monitoring, read-only: a LOINC code, a value in a UCUM unit, when it was taken and whether a "
        + "device or a person entered it. Reads and searches need observations.read.");

    /// <summary>Gets every exported type, in the order of the CapabilityStatement.</summary>
    public static IReadOnlyList<FhirExportResource> All { get; } = [CarePlan, Task, Observation];
}
