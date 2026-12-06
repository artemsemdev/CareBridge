using System.Diagnostics.CodeAnalysis;
using Hl7.Fhir.Model;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// The logical ids of exported resources: a CareBridge id is a GUID, and its FHIR id is the GUID's lower-case
/// hyphenated form (<c>D</c>), which matches R4's id pattern (<c>[A-Za-z0-9\-\.]{1,64}</c>).
/// </summary>
public static class FhirIds
{
    /// <summary>Returns the FHIR id of a CareBridge id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The FHIR id.</returns>
    public static string Of(Guid id) => id.ToString("D");

    /// <summary>Reads a CareBridge id from a FHIR id: a GUID in the <c>D</c> form, not empty.</summary>
    /// <param name="id">The FHIR id from the URL.</param>
    /// <param name="value">The id.</param>
    /// <returns><see langword="true"/> for a GUID; any other id names no CareBridge resource.</returns>
    public static bool TryParse([NotNullWhen(true)] string? id, out Guid value) =>
        Guid.TryParseExact(id, "D", out value) && value != Guid.Empty;
}

/// <summary>The references between exported resources (#115).</summary>
public static class FhirReferences
{
    /// <summary>
    /// The patient of a case, as every exported resource names it (<c>CarePlan.subject</c>, <c>Task.for</c>,
    /// <c>Observation.subject</c>): a logical reference to a <c>Patient</c> by an identifier of
    /// <see cref="FhirConventions.CaseSystem"/> whose value is the case id. CareBridge serves no Patient resource; a
    /// reader with <c>cases.read</c> finds the case's synthetic patient reference with the REST API.
    /// </summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The reference.</returns>
    public static ResourceReference PatientOfCase(Guid caseId) => new()
    {
        Type = "Patient",
        Identifier = new Identifier(FhirConventions.CaseSystem, FhirIds.Of(caseId)),
    };

    /// <summary>A CareBridge user, by the subject of their token: a logical reference to a <c>Practitioner</c>.</summary>
    /// <param name="subject">The subject.</param>
    /// <returns>The reference.</returns>
    public static ResourceReference User(string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        return new ResourceReference { Type = "Practitioner", Identifier = new Identifier(FhirConventions.UserSystem, subject) };
    }

    /// <summary>A literal reference to another exported resource of the same FHIR base, <c>{type}/{id}</c>.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="id">The id.</param>
    /// <returns>The reference.</returns>
    public static ResourceReference To(string type, Guid id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        return new ResourceReference($"{type}/{FhirIds.Of(id)}");
    }
}
