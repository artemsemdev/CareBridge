using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Fhir.Validation;
using CareManagement.Api.Tests.Features;
using CareManagement.Api.Tests.Infrastructure;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// The CarePlan export over HTTP with the database (#115): <c>GET /fhir/r4/CarePlan/{id}</c> and the search by the patient
/// of a case, and the 404. The plan a case opens with is the one the REST API serves.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class CarePlanFhirExportTests(CareManagementApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ACasesPlan_IsReadAsAnR4CarePlan_OfThePatientOfTheCase_WithoutThePatientReference()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();
        var (opened, _) = await CaseApi.OpenAsync(cora, patientRef);
        using var rest = await CarePlanApi.GetAsync(cora, opened.Id);
        var plan = await CarePlanApi.ReadAsync(rest);
        using var omar = factory.CreateClient(Personas.Omar);

        using var response = await omar.GetAsync(new Uri($"/fhir/r4/CarePlan/{plan.Id}", UriKind.Relative), CancellationToken);

        var (resource, json) = await FhirHttp.ShouldBeResourceAsync(response, "CarePlan");
        resource["id"]!.GetValue<string>().ShouldBe(plan.Id.ToString());
        resource["status"]!.GetValue<string>().ShouldBe(plan.Status.ToString().ToLowerInvariant());
        resource["intent"]!.GetValue<string>().ShouldBe("plan");
        resource["activity"]!.AsArray().Count.ShouldBe(plan.Milestones.Count);
        resource["activity"]![0]!["detail"]!["code"]!["coding"]![0]!["code"]!.GetValue<string>().ShouldBe(plan.Milestones[0].Code);
        FhirHttp.CaseOf(resource["subject"]).ShouldBe(opened.Id);

        // careplans.read does not show the synthetic patient reference: cases.read does, through the case.
        json.ShouldNotContain(patientRef);
    }

    [IntegrationFact]
    public async Task ACasesPlans_AreSearchedByItsPatient()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(cora);
        await CarePlanApi.OpenAsync(cora);
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(FhirHttp.SearchUri("CarePlan", caseId, "_count=1"), CancellationToken);

        var (resources, next, _) = await FhirHttp.ShouldBeSearchsetAsync(response, "CarePlan");
        var found = resources.ShouldHaveSingleItem();
        found["id"]!.GetValue<string>().ShouldBe(plan.Id.ToString());
        FhirHttp.CaseOf(found["subject"]).ShouldBe(caseId);
        next.ShouldBeNull();
    }

    [IntegrationFact]
    public async Task ACaseWithoutAPlan_IsAnEmptySearchset()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(FhirHttp.SearchUri("CarePlan", Guid.CreateVersion7()), CancellationToken);

        (await FhirHttp.ShouldBeSearchsetAsync(response, "CarePlan")).Resources.ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AnUnknownPlan_Is404_AsAnOperationOutcome()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(new Uri($"/fhir/r4/CarePlan/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [IntegrationFact]
    public async Task ACursorThatIsNotOneOfTheExport_Is400_OnTheCursor()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(FhirHttp.SearchUri("CarePlan", Guid.CreateVersion7(), "cursor=not-a-cursor"), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "invalid");
        outcome["issue"]![0]!["expression"]![0]!.GetValue<string>().ShouldBe("cursor");
    }
}
