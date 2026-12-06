using CareBridge.BuildingBlocks.Fhir;
using CareManagement.Api.Features.FhirIntake;
using Hl7.Fhir.Model;

namespace CareManagement.Api.Features.Fhir;

/// <summary>
/// The <c>CapabilityStatement</c> of the FHIR base, served at <c>GET /fhir/r4/metadata</c> (ADR-022): what a FHIR client
/// can do at the BFF's <c>/fhir/r4</c>, whichever context serves it. Care-management owns the <c>metadata</c> path, so the
/// statement lists its own intake and every exported type of <see cref="FhirExports"/>, including the Task and
/// Observation that coordination and monitoring serve (#115): a client discovers the whole base from one statement. It is
/// built in code from fixed values, so it is the same on every instance and a snapshot test
/// (tests/CareManagement.Api.Tests) catches every change. A new FHIR interaction adds its resource or system interaction
/// here, or its type to <see cref="FhirExports"/>.
/// </summary>
internal static class FhirCapabilities
{
    /// <summary>The canonical URL of the statement.</summary>
    public const string Url = FhirConventions.CanonicalBase + "/CapabilityStatement/carebridge-fhir-facade";

    /// <summary>The date of the statement's current content; change it with the content.</summary>
    public const string Date = "2026-12-06";

    /// <summary>Builds the statement.</summary>
    /// <param name="valueSet">The value set intake checks diagnoses against.</param>
    /// <returns>A new statement.</returns>
    public static CapabilityStatement Build(DischargeDiagnosisValueSet valueSet)
    {
        ArgumentNullException.ThrowIfNull(valueSet);

        return new CapabilityStatement
        {
            Id = "carebridge-fhir-facade",
            Url = Url,
            Version = "1",
            Name = "CareBridgeFhirFacade",
            Title = "CareBridge FHIR R4 facade",
            Status = PublicationStatus.Active,
            Experimental = true,
            Date = Date,
            Publisher = "CareBridge",
            Description = new Markdown(
                "A FHIR R4 facade over CareBridge: a hospital discharge arrives as a transaction Bundle of one Patient, one "
                + "Encounter and its Conditions and becomes a post-discharge case with an active care plan (care-management), "
                + "and the case's care plan, tasks and readings can be read back as CarePlan, Task and Observation resources "
                + "(care-management, coordination and monitoring). No FHIR resource is stored: intake maps the resources onto "
                + "the domain, and the export maps the domain's data. Synthetic data only."),
            Kind = CapabilityStatementKind.Instance,
            Software = new CapabilityStatement.SoftwareComponent { Name = "CareBridge" },
            Implementation = new CapabilityStatement.ImplementationComponent
            {
                Description = "CareBridge FHIR R4 facade, reached through the CareBridge BFF at /fhir/r4",
            },
            FhirVersion = FHIRVersion.N4_0_1,
            Format = ["json", FhirConventions.MediaType],
            Rest =
            [
                new CapabilityStatement.RestComponent
                {
                    Mode = CapabilityStatement.RestfulCapabilityMode.Server,
                    Documentation = new Markdown(
                        "Errors are OperationOutcome resources: 400 for a body that is not valid FHIR R4 JSON or a search the "
                        + "facade does not support, 404 for a resource that does not exist, 413 for a body above 1 MiB, 415 for "
                        + "another media type, 422 for a Bundle that breaks the intake rules, 409 for a conflict, 401 and 403 "
                        + "for authentication and authorization. " + FhirExportCapabilities.SearchDocumentation),
                    Security = new CapabilityStatement.SecurityComponent
                    {
                        Cors = false,
                        Service =
                        [
                            new CodeableConcept("http://terminology.hl7.org/CodeSystem/restful-security-service", "OAuth", "OAuth"),
                        ],
                        Description = new Markdown(
                            "Reached only through the CareBridge BFF, with its session cookie and the X-CSRF: 1 header. The BFF "
                            + "calls the context that serves the path with an OAuth 2.0 bearer token for that context's audience. "
                            + "Reading this statement needs the cases.read permission; a transaction needs cases.write; each "
                            + "exported type needs the permission its documentation names. SMART on FHIR scopes are not "
                            + "supported."),
                    },
                    Resource =
                    [
                        Resource("Patient", "Accepted only inside a transaction Bundle. CareBridge keeps only its "
                            + $"identifier of the system {FhirConventions.PatientRefSystem}: a synthetic reference, PT- and 6 to 10 "
                            + "digits. Other patient data is read past and never stored."),
                        Resource("Encounter", "Accepted only inside a transaction Bundle: the finished hospital stay. "
                            + "Its period.end is the discharge date, at most 365 days ago."),
                        Resource("Condition", "Accepted only inside a transaction Bundle. The code needs an ICD-10-CM "
                            + $"coding ({FhirConventions.Icd10CmSystem}) from the value set {valueSet.Url}|{valueSet.Version}. "
                            + "The primary diagnosis is the Condition that Encounter.diagnosis ranks 1, or the only one."),
                        .. FhirExports.All.Select(FhirExportCapabilities.Resource),
                    ],
                    Interaction =
                    [
                        new CapabilityStatement.SystemInteractionComponent
                        {
                            Code = CapabilityStatement.SystemRestfulInteraction.Transaction,
                            Documentation = new Markdown(
                                "POST [base] or POST [base]/Bundle: a transaction Bundle of one Patient, one Encounter and one "
                                + "or more Conditions, each entry a POST of its resource type. It opens one case and activates "
                                + "its care plan, in one database transaction; the response is a transaction-response Bundle. "
                                + "An Idempotency-Key header makes a retry safe."),
                        },
                    ],
                },
            ],
        };
    }

    private static CapabilityStatement.ResourceComponent Resource(string type, string documentation) => new()
    {
        Type = type,
        Documentation = new Markdown(documentation),
    };
}
