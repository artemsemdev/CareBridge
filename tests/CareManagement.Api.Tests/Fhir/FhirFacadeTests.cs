using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Tests.Infrastructure;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// The FHIR R4 facade over HTTP where no database is needed (ADR-022): the CapabilityStatement and its snapshot, and every
/// kind of error as an <c>OperationOutcome</c> in <c>application/fhir+json</c>, from the facade's own checks and from
/// ASP.NET Core (401, 403, 404, 405). Runs on <see cref="CareManagementAuthorizationFactory"/>, the real host without a
/// database or broker: every request here is answered before intake touches either.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class FhirFacadeTests(CareManagementAuthorizationFactory factory)
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheCapabilityStatement_IsServedAsFhirJson_AndMatchesItsSnapshot()
    {
        using var client = Client(Personas.DrLee);

        using var response = await client.GetAsync(new Uri("/fhir/r4/metadata", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        var statement = JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken)).ShouldNotBeNull();
        statement["resourceType"]!.GetValue<string>().ShouldBe("CapabilityStatement");
        statement["fhirVersion"]!.GetValue<string>().ShouldBe("4.0.1");

        await Verify(statement.ToJsonString(Indented), extension: "json")
            .UseDirectory("Snapshots")
            .UseFileName("CapabilityStatement");
    }

    [Fact]
    public async Task TheCapabilityStatement_NeedsCasesRead()
    {
        using var client = Client(Personas.Ava);

        using var response = await client.GetAsync(new Uri("/fhir/r4/metadata", UriKind.Relative), CancellationToken);

        await ShouldBeOutcomeAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task AnAnonymousCaller_GetsA401Outcome_WithTheBearerChallenge()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(new Uri("/fhir/r4/Bundle", UriKind.Relative), FhirSamples.Content("{}"), CancellationToken);

        await ShouldBeOutcomeAsync(response, HttpStatusCode.Unauthorized, "login");
        response.Headers.WwwAuthenticate.ShouldContain(challenge => challenge.Scheme == "Bearer");
    }

    [Theory]
    [InlineData("dr-lee")]
    [InlineData("omar")]
    [InlineData("ava")]
    public async Task Intake_NeedsCasesWrite(string persona)
    {
        using var client = Client(Personas.ByKey(persona));

        using var response = await PostAsync(client, FhirSamples.Recent("heart-failure-discharge.json"));

        await ShouldBeOutcomeAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/fhir+xml")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task ABodyOfAnotherMediaType_Gets415(string mediaType)
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, FhirSamples.Recent("heart-failure-discharge.json"), mediaType);

        await ShouldBeOutcomeAsync(response, HttpStatusCode.UnsupportedMediaType, "not-supported");
    }

    [Fact]
    public async Task PlainJson_IsAcceptedAsAMediaType()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, """{"resourceType":"Bundle","type":"batch"}""", "application/json");

        await ShouldBeOutcomeAsync(response, HttpStatusCode.UnprocessableEntity, "business-rule");
    }

    [Fact]
    public async Task BrokenJson_Gets400()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, """{"resourceType":"Bundle",""");

        await ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "structure");
    }

    [Fact]
    public async Task InvalidR4_Gets400_WithTheElementAtFault()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, Encoding.UTF8.GetString(FhirSamples.Bytes("invalid/encounter-without-class.json")));

        var outcome = await ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "required");
        outcome["issue"]![0]!["expression"]![0]!.GetValue<string>().ShouldBe("Bundle.entry[1].resource.class");
    }

    [Fact]
    public async Task AResourceOtherThanABundle_Gets400()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, """{"resourceType":"Patient","active":true}""");

        await ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "invalid");
    }

    [Fact]
    public async Task ABundleThatBreaksTheIntakeRules_Gets422_WithTheElementAtFault()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, FhirSamples.Recent("invalid/diagnosis-outside-value-set.json"));

        var outcome = await ShouldBeOutcomeAsync(response, HttpStatusCode.UnprocessableEntity, "code-invalid");
        outcome["issue"]![0]!["expression"]![0]!.GetValue<string>().ShouldBe("Bundle.entry[2].resource.code.coding[0].code");
    }

    [Fact]
    public async Task ABodyAboveOneMebibyte_Gets413()
    {
        using var client = Client(Personas.Cora);

        using var response = await PostAsync(client, new string(' ', FhirConventions.MaxRequestBodyBytes) + "{}");

        await ShouldBeOutcomeAsync(response, HttpStatusCode.RequestEntityTooLarge, "too-costly");
    }

    [Fact]
    public async Task ARouteTheFacadeDoesNotServe_Gets404_AndAnotherMethod405()
    {
        using var client = Client(Personas.Cora);

        using var unknown = await client.GetAsync(new Uri("/fhir/r4/Patient/PT-0091001", UriKind.Relative), CancellationToken);
        using var wrongMethod = await client.GetAsync(new Uri("/fhir/r4/Bundle", UriKind.Relative), CancellationToken);

        await ShouldBeOutcomeAsync(unknown, HttpStatusCode.NotFound, "not-found");
        await ShouldBeOutcomeAsync(wrongMethod, HttpStatusCode.MethodNotAllowed, "not-supported");
    }

    [Fact]
    public async Task TheRestApi_KeepsItsProblemDetails()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/cases", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string mediaType = FhirConventions.MediaType) =>
        await client.PostAsync(new Uri("/fhir/r4/Bundle", UriKind.Relative), FhirSamples.Content(body, mediaType), CancellationToken);

    /// <summary>Asserts an error <c>OperationOutcome</c>: the status, FHIR JSON, the first issue's type and the trace id.</summary>
    private static async Task<JsonNode> ShouldBeOutcomeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, raw);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        var outcome = JsonNode.Parse(raw).ShouldNotBeNull();
        outcome["resourceType"]!.GetValue<string>().ShouldBe("OperationOutcome");
        var issue = outcome["issue"]![0]!;
        issue["severity"]!.GetValue<string>().ShouldBe("error");
        issue["code"]!.GetValue<string>().ShouldBe(code);
        issue["diagnostics"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        var extension = outcome["extension"]!.AsArray().ShouldHaveSingleItem()!;
        extension["url"]!.GetValue<string>().ShouldBe(FhirConventions.TraceIdExtension);
        extension["valueString"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        return outcome;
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
