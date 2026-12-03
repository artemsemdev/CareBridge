using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Tests.Features;

/// <summary><c>GET /api/v1/cases/{id}</c>: one case with its care plan and its ETag.</summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class GetCaseTests(CareManagementApiFactory factory)
{
    [IntegrationFact]
    public async Task GetCase_Existing_Returns200WithTheCaseAndTheETagOfIntake()
    {
        using var writer = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(writer, CaseApi.NewPatientRef());
        using var reader = factory.CreateClient(Personas.DrLee);

        using var response = await CaseApi.GetCaseAsync(reader, opened.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.ETag.ShouldBe(etag, "nothing changed since intake");
        var read = await CaseApi.ReadCaseAsync(response);
        read.Id.ShouldBe(opened.Id);
        read.Status.ShouldBe(CaseStatus.Active);
        read.CarePlan.ShouldNotBeNull().Milestones.Select(milestone => milestone.Id)
            .ShouldBe(opened.CarePlan!.Milestones.Select(milestone => milestone.Id), "the milestones keep the template's order");
    }

    [IntegrationFact]
    public async Task GetCase_Unknown_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.GetCaseAsync(client, Guid.NewGuid());

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task GetCase_EmptyId_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.GetCaseAsync(client, Guid.Empty);

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe(["id"]);
    }

    [IntegrationFact]
    public async Task GetCase_NotAGuid_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync("/api/v1/cases/not-a-guid", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the route constraint does not match");
    }
}
