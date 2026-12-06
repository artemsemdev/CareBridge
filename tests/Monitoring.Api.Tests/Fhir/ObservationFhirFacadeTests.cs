using System.Net;
using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.Fhir.Validation;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Fhir;

/// <summary>
/// The Observation export over HTTP without a database (#115): what is answered before the read runs, each an
/// <c>OperationOutcome</c>. The permission of each persona is in the authorization matrix.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class ObservationFhirFacadeTests(MonitoringAuthorizationFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("omar")]
    [InlineData("ava")]
    public async Task APersonaWithoutObservationsRead_Gets403(string persona)
    {
        using var client = Client(Personas.ByKey(persona));

        using var response = await client.GetAsync(FhirHttp.SearchUri("Observation", Guid.CreateVersion7()), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task AnAnonymousCaller_Gets401()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/fhir/r4/Observation/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Unauthorized, "login");
    }

    [Theory]
    [InlineData("PT-900001")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AnIdThatIsNotACareBridgeId_Is404(string id)
    {
        using var client = Client(Personas.DrLee);

        using var response = await client.GetAsync(new Uri($"/fhir/r4/Observation/{id}", UriKind.Relative), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
        outcome.ToJsonString().ShouldNotContain(id);
    }

    [Theory]
    [InlineData("/fhir/r4/Observation", "required")]
    [InlineData("/fhir/r4/Observation?patient=Patient/PT-900001", "not-supported")]
    [InlineData("/fhir/r4/Observation?patient:identifier=PT-900001", "invalid")]
    [InlineData("/fhir/r4/Observation?code=8867-4&patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C0190d000-0000-7000-8000-000000900001", "not-supported")]
    public async Task ASearchWithoutExactlyOneCase_Is400(string url, string code)
    {
        using var client = Client(Personas.DrLee);

        using var response = await client.GetAsync(new Uri(url, UriKind.Relative), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, code);
        outcome.ToJsonString().ShouldNotContain("PT-900001");
    }

    private HttpClient Client(Persona persona)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.Tokens.CreateToken(persona, MonitoringApiFactory.Audience));
        return client;
    }
}
