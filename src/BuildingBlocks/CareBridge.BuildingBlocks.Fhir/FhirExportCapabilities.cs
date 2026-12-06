using Hl7.Fhir.Model;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>The CapabilityStatement entries of the read-only export (#115): one per type of <see cref="FhirExports"/>.</summary>
public static class FhirExportCapabilities
{
    /// <summary>What the statement says about searching, at the level of the REST component.</summary>
    public const string SearchDocumentation =
        "The exported types (CarePlan, Task, Observation) are read-only: read by id and a search by patient. Every exported "
        + "resource names its patient as the patient of a CareBridge case, a logical reference whose identifier has the "
        + "system " + FhirConventions.CaseSystem + " and the case id as its value. A search takes exactly that identifier, "
        + "patient:identifier=" + FhirConventions.CaseSystem + "|{case id}, and _count (1 to 100, default 25); it returns a "
        + "searchset Bundle whose next link carries an opaque cursor. Other parameters are refused with 400.";

    /// <summary>Builds the entry of an exported type: read and search-type, with the <c>patient</c> search parameter.</summary>
    /// <param name="resource">The type.</param>
    /// <returns>The entry.</returns>
    public static CapabilityStatement.ResourceComponent Resource(FhirExportResource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return new CapabilityStatement.ResourceComponent
        {
            Type = resource.Type,
            Profile = $"http://hl7.org/fhir/StructureDefinition/{resource.Type}",
            Documentation = new Markdown($"{resource.Documentation} Served by the {resource.Context} context."),
            Interaction =
            [
                new CapabilityStatement.ResourceInteractionComponent { Code = CapabilityStatement.TypeRestfulInteraction.Read },
                new CapabilityStatement.ResourceInteractionComponent { Code = CapabilityStatement.TypeRestfulInteraction.SearchType },
            ],
            ReadHistory = false,
            UpdateCreate = false,
            SearchParam =
            [
                new CapabilityStatement.SearchParamComponent
                {
                    Name = "patient",
                    Definition = resource.PatientSearchParameter,
                    Type = SearchParamType.Reference,
                    Documentation = new Markdown(
                        $"Only with the :identifier modifier and one identifier of the system {FhirConventions.CaseSystem}: "
                        + "the resources of that case."),
                },
            ],
        };
    }
}
