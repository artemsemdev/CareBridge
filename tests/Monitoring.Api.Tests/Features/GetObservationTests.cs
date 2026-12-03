using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Features;

/// <summary><c>GET /api/v1/observations/{id}</c>.</summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class GetObservationTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Get_UnknownId_Returns404()
    {
        using var client = factory.CreateClient(Personas.DrLee);
        var id = Guid.CreateVersion7();

        using var response = await client.GetAsync($"/api/v1/observations/{id}", CancellationToken);

        (await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound)).GetProperty("detail").GetString()
            .ShouldBe($"Observation {id} does not exist.");
    }

    [IntegrationFact]
    public async Task Get_EmptyId_Returns400()
    {
        using var client = factory.CreateClient(Personas.DrLee);

        using var response = await client.GetAsync($"/api/v1/observations/{Guid.Empty}", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["id"]);
    }
}
