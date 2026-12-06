using System.Text;
using CareBridge.BuildingBlocks.Fhir;
using Firely.Fhir.Validation;
using Hl7.Fhir.ElementModel;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Specification;
using Hl7.Fhir.Specification.Source;
using Hl7.Fhir.Specification.Terminology;

namespace CareBridge.Fhir.Validation;

/// <summary>
/// Validates FHIR JSON against the R4 (4.0.1) core specification with the Firely validator (#115, ADR-022): structure,
/// cardinality, data types and primitive formats, the invariants of each StructureDefinition (FHIRPath constraints) and
/// the required bindings of R4's own value sets. The specification comes from <c>specification.zip</c>
/// (Hl7.Fhir.Specification.Data.R4), copied next to the test assembly, so it needs no network and no terminology server.
/// </summary>
/// <remarks>
/// The JSON is validated as it is written, through the R4 StructureDefinitions, rather than as an SDK object: the SDK's
/// shared model differs from R4 in places (Bundle.link.relation is a code in the model and a string in R4), and what a
/// client receives is the JSON. Linked into the API test projects that export FHIR (tests/*.Api.Tests).
/// </remarks>
internal static class R4Validator
{
    private static readonly Lazy<(Validator Validator, IStructureDefinitionSummaryProvider Provider)> Instance = new(Create);

    private static readonly Lock Gate = new();

    /// <summary>Validates FHIR JSON against R4.</summary>
    /// <param name="json">One resource as FHIR JSON.</param>
    /// <returns>The validator's outcome.</returns>
    public static OperationOutcome Validate(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var (validator, provider) = Instance.Value;
        lock (Gate)
        {
            ElementNode element;
            try
            {
                element = ElementNode.FromElement(FhirJsonNode.Parse(json).ToTypedElement(provider));
            }
            catch (Exception exception) when (exception is StructuralTypeException or FormatException or FhirJsonException)
            {
                // A primitive that is not of its type (a dateTime "yesterday") stops the typed reader before validation.
                return new OperationOutcome
                {
                    Issue =
                    [
                        new OperationOutcome.IssueComponent
                        {
                            Severity = OperationOutcome.IssueSeverity.Error,
                            Code = OperationOutcome.IssueType.Structure,
                            Diagnostics = exception.Message,
                        },
                    ],
                };
            }

            return validator.Validate(element, null!);
        }
    }

    /// <summary>
    /// Asserts that FHIR JSON is valid R4: the validator reports no error and no warning, except two warnings offline
    /// validation cannot avoid. A MIME type (<c>CapabilityStatement.format</c>) is bound to BCP 13, a code system outside
    /// the specification package, which only a terminology server can expand. And the trace id of an
    /// <c>OperationOutcome</c> is an extension of CareBridge's own (<see cref="FhirConventions.TraceIdExtension"/>), whose
    /// StructureDefinition is not published, so the validator cannot resolve it. The validator says so as a warning in
    /// both cases, and checks the rest of the element.
    /// </summary>
    /// <param name="json">One resource as FHIR JSON.</param>
    public static void ShouldBeValidR4(string json)
    {
        var outcome = Validate(json);
        var issues = outcome.Issue
            .Where(issue => issue.Severity is OperationOutcome.IssueSeverity.Fatal or OperationOutcome.IssueSeverity.Error
                or OperationOutcome.IssueSeverity.Warning)
            .Where(issue => !IsMimeTypeExpansionWarning(issue) && !IsUnpublishedExtensionWarning(issue))
            .ToList();
        issues.ShouldBeEmpty(Describe(issues));
    }

    /// <summary>Asserts that a resource, written as FHIR JSON, is valid R4.</summary>
    /// <param name="resource">The resource.</param>
    public static void ShouldBeValidR4(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ShouldBeValidR4(new FhirJsonSerializer().SerializeToString(resource));
    }

    /// <summary>Lists issues, one per line, for an assertion message.</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>The text.</returns>
    public static string Describe(IEnumerable<OperationOutcome.IssueComponent> issues)
    {
        var text = new StringBuilder("R4 validation issues:");
        foreach (var issue in issues)
        {
            text.Append('\n').Append(issue.Severity).Append(' ').Append(issue.Code).Append(" at ")
                .Append(string.Join(", ", issue.Expression)).Append(": ").Append(issue.Details?.Text ?? issue.Diagnostics);
        }

        return text.ToString();
    }

    private static bool IsMimeTypeExpansionWarning(OperationOutcome.IssueComponent issue) =>
        issue.Severity == OperationOutcome.IssueSeverity.Warning
        && (issue.Details?.Text ?? issue.Diagnostics ?? string.Empty).Contains("cannot find codesystem 'urn:ietf:bcp:13'", StringComparison.Ordinal);

    private static bool IsUnpublishedExtensionWarning(OperationOutcome.IssueComponent issue) =>
        issue.Severity == OperationOutcome.IssueSeverity.Warning
        && (issue.Details?.Text ?? issue.Diagnostics ?? string.Empty).Contains(
            $"Unable to resolve reference to extension '{FhirConventions.CanonicalBase}/StructureDefinition/",
            StringComparison.Ordinal);

    private static (Validator, IStructureDefinitionSummaryProvider) Create()
    {
        var source = new CachedResolver(ZipSource.CreateValidationSource());
        var terminology = new LocalTerminologyService(source.AsAsync());
        return (new Validator(source, terminology), new StructureDefinitionSummaryProvider(source));
    }
}
