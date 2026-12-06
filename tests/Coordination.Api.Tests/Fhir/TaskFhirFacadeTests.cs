using System.Net;
using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.Fhir.Validation;
using Coordination.Api.Tests.Infrastructure;

namespace Coordination.Api.Tests.Fhir;

/// <summary>
/// The Task export over HTTP without a database (#115): what is answered before the read runs, each an
/// <c>OperationOutcome</c>. The permission of each persona is in the authorization matrix.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class TaskFhirFacadeTests(CoordinationAuthorizationFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAuditor_Gets403()
    {
        using var client = Client(Personas.Ava);

        using var response = await client.GetAsync(FhirHttp.SearchUri("Task", Guid.CreateVersion7()), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task AnAnonymousCaller_Gets401()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(FhirHttp.SearchUri("Task", Guid.CreateVersion7()), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Unauthorized, "login");
    }

    [Theory]
    [InlineData("PT-900001")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AnIdThatIsNotACareBridgeId_Is404(string id)
    {
        using var client = Client(Personas.Omar);

        using var response = await client.GetAsync(new Uri($"/fhir/r4/Task/{id}", UriKind.Relative), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
        outcome.ToJsonString().ShouldNotContain(id);
    }

    [Theory]
    [InlineData("/fhir/r4/Task", "required")]
    [InlineData("/fhir/r4/Task?patient=Patient/PT-900001", "not-supported")]
    [InlineData("/fhir/r4/Task?status=ready&patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C0190d000-0000-7000-8000-000000900001", "not-supported")]
    [InlineData("/fhir/r4/Task?patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fpatient-ref%7CPT-900001", "invalid")]
    public async Task ASearchWithoutExactlyOneCase_Is400(string url, string code)
    {
        using var client = Client(Personas.Omar);

        using var response = await client.GetAsync(new Uri(url, UriKind.Relative), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, code);
        outcome.ToJsonString().ShouldNotContain("PT-900001");
    }

    private HttpClient Client(Persona persona)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.Tokens.CreateToken(persona, CoordinationApiFactory.Audience));
        return client;
    }
}
