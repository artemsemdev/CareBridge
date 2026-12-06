using System.Net;
using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.Fhir.Validation;
using CareManagement.Api.Tests.Infrastructure;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// The CarePlan export over HTTP without a database (#115): what is answered before the read runs, each an
/// <c>OperationOutcome</c>, and the served CapabilityStatement as valid R4. The permission of each persona is in the
/// authorization matrix.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class CarePlanFhirFacadeTests(CareManagementAuthorizationFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheCapabilityStatement_IsValidR4_AndDeclaresTheReadAndSearchOfEachExportedType()
    {
        using var client = Client(Personas.DrLee);

        using var response = await client.GetAsync(new Uri("/fhir/r4/metadata", UriKind.Relative), CancellationToken);

        var (statement, _) = await FhirHttp.ShouldBeResourceAsync(response, "CapabilityStatement");
        var resources = statement["rest"]![0]!["resource"]!.AsArray();
        foreach (var type in new[] { "CarePlan", "Task", "Observation" })
        {
            var resource = resources.Single(resource => resource!["type"]!.GetValue<string>() == type)!;
            resource["interaction"]!.AsArray().Select(interaction => interaction!["code"]!.GetValue<string>()).ShouldBe(["read", "search-type"]);
            resource["searchParam"]!.AsArray().ShouldHaveSingleItem()!["name"]!.GetValue<string>().ShouldBe("patient");
        }
    }

    [Fact]
    public async Task TheAuditor_Gets403()
    {
        using var client = Client(Personas.Ava);

        using var response = await client.GetAsync(new Uri($"/fhir/r4/CarePlan/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task AnAnonymousCaller_Gets401()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(FhirHttp.SearchUri("CarePlan", Guid.CreateVersion7()), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.Unauthorized, "login");
    }

    [Theory]
    [InlineData("PT-900001")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AnIdThatIsNotACareBridgeId_Is404(string id)
    {
        using var client = Client(Personas.DrLee);

        using var response = await client.GetAsync(new Uri($"/fhir/r4/CarePlan/{id}", UriKind.Relative), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
        outcome.ToJsonString().ShouldNotContain(id);
    }

    [Theory]
    [InlineData("/fhir/r4/CarePlan", "required")]
    [InlineData("/fhir/r4/CarePlan?subject=Patient/PT-900001", "not-supported")]
    [InlineData("/fhir/r4/CarePlan?patient:identifier=PT-900001", "invalid")]
    [InlineData("/fhir/r4/CarePlan?_count=0&patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C0190d000-0000-7000-8000-000000900001", "invalid")]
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
            factory.Tokens.CreateToken(persona, CareManagementApiFactory.Audience));
        return client;
    }
}
