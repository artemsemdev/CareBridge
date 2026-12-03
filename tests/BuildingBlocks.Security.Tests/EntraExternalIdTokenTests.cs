using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuildingBlocks.Security.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// A service configured as a context API is in Azure (#203): Entra External ID v2 access tokens, signed by a test key
/// that the real JwtBearer handler finds in the (in-memory) discovery document. Accepted only with the API's client ID in
/// <c>aud</c>, the BFF's client ID in <c>azp</c> and the tenant's issuer; permissions come from Entra's <c>roles</c>
/// claim through the same ADR-018 §4 matrix as Keycloak's realm roles.
/// </summary>
public sealed class EntraExternalIdTokenTests : IAsyncLifetime
{
    private SecuredTestApp _app = null!;

    public static TheoryData<string> AllPersonas => Personas.AllKeysAsTheoryData;

    public static TheoryData<string, string> WrongAudiences => new()
    {
        { "another context's API", EntraTestTenant.OtherApiClientId },
        { "the API's identifier URI (v1 tokens)", EntraTestTenant.ApiIdentifierUri },
        { "the BFF itself (its ID token)", EntraTestTenant.BffClientId },
        { "the local realm's audience", "carebridge-care-management" },
    };

    public static TheoryData<string, string?> WrongAuthorizedParties => new()
    {
        { "missing", null },
        { "another app of the tenant", EntraTestTenant.OtherApiClientId },
        { "the local realm's BFF client", TestTokenIssuer.DefaultAuthorizedParty },
    };

    public static TheoryData<string, string> WrongIssuers => new()
    {
        { "another external tenant", EntraTestTenant.IssuerOf(EntraTestTenant.OtherTenantId) },
        { "the authority's host instead of the tenant ID", EntraTestTenant.Authority },
        { "the workforce endpoint", $"https://login.microsoftonline.com/{EntraTestTenant.TenantId}/v2.0" },
        { "the local realm", TestTokenIssuer.DefaultIssuer },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        _app = await SecuredTestApp.StartAsync(
            SecuredTestApp.MapCaseEndpoints,
            trust: (builder, keys) => EntraTestTenant.Trust(builder, keys));

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task GetAuditEntries_EntraToken_Returns200OnlyWithAuditRead(string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, persona));

        using var response = await client.GetAsync(new Uri("/api/v1/audit/entries", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(persona.IsGranted(Permissions.Audit.Read) ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task CurrentActor_EntraToken_HasThePermissionsOfItsAppRoles(string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        var token = EntraTestTenant.CreateAccessToken(_app.Tokens, persona);
        using var client = ClientWith(token);

        var actor = await client.GetFromJsonAsync<Actor>("/api/v1/me", CancellationToken);

        actor.ShouldNotBeNull();
        actor.ShouldSatisfyAllConditions(
            () => actor.Roles.ShouldBe([persona.Role]),
            () => actor.Permissions.ShouldBe(RolePermissions.For([persona.Role])),
            () => actor.DisplayName.ShouldBe(persona.DisplayName),
            // Entra's sub is pairwise: the subject this API sees, not the persona's Keycloak subject.
            () => actor.Subject.ShouldNotBe(persona.Subject),
            () => actor.Subject.ShouldNotBeNullOrWhiteSpace());
    }

    [Fact]
    public async Task GetCase_EntraTokenWithSeveralRoles_HasTheUnionOfTheirPermissions()
    {
        // Omar alone may not write cases; with CareCoordinator as well, he may.
        var token = EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Omar, roles: [Roles.OpsManager, Roles.CareCoordinator]);
        using var client = ClientWith(token);

        using var response = await client.PostAsync(new Uri("/api/v1/cases", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [MemberData(nameof(WrongAudiences))]
    public async Task GetCase_EntraTokenWithAnotherAudience_Returns401(string why, string audience)
    {
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Cora, audience: audience));

        using var response = await GetCaseAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, why);
    }

    [Theory]
    [MemberData(nameof(WrongAuthorizedParties))]
    public async Task GetCase_EntraTokenNotIssuedToTheBff_Returns401(string why, string? authorizedParty)
    {
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Cora, authorizedParty: authorizedParty));

        using var response = await GetCaseAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, why);
    }

    [Theory]
    [MemberData(nameof(WrongIssuers))]
    public async Task GetCase_EntraTokenFromAnotherIssuer_Returns401(string why, string issuer)
    {
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Cora, issuer: issuer));

        using var response = await GetCaseAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, why);
    }

    [Fact]
    public async Task GetCase_ValidEntraToken_Returns200()
    {
        // The control for the rejections above: the same persona and endpoint with every claim right gets through.
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Cora));

        using var response = await GetCaseAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Admin")]
    [InlineData("carecoordinator")]
    public async Task GetCase_EntraTokenWithoutAKnownRole_Returns403(string rolesClaim)
    {
        // "" leaves the roles claim out: a user without an app role assignment on the API.
        string[] roles = rolesClaim.Length == 0 ? [] : [rolesClaim];

        // Authenticated (signature, issuer, audience and azp are right), but no app role that grants cases.read; role
        // names are compared exactly, as setup-entra.ps1 defines them from the realm file.
        using var client = ClientWith(EntraTestTenant.CreateAccessToken(_app.Tokens, Personas.Cora, roles: roles));

        using var response = await GetCaseAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetCase_ConfiguredIssuer_IsTheOnlyOneAccepted_EvenIfTheDiscoveryDocumentNamesAnother()
    {
        // A discovery document naming another issuer does not widen what the service trusts: the configured issuer wins.
        await using var app = await SecuredTestApp.StartAsync(
            SecuredTestApp.MapCaseEndpoints,
            trust: (builder, keys) => EntraTestTenant.Trust(builder, keys, metadataIssuer: EntraTestTenant.Authority));

        using var fromMetadataIssuer = app.CreateClient();
        fromMetadataIssuer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", EntraTestTenant.CreateAccessToken(app.Tokens, Personas.Cora, issuer: EntraTestTenant.Authority));
        using var fromConfiguredIssuer = app.CreateClient();
        fromConfiguredIssuer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", EntraTestTenant.CreateAccessToken(app.Tokens, Personas.Cora));

        using var rejected = await GetCaseAsync(fromMetadataIssuer);
        using var accepted = await GetCaseAsync(fromConfiguredIssuer);

        rejected.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static Task<HttpResponseMessage> GetCaseAsync(HttpClient client) =>
        client.GetAsync(new Uri($"/api/v1/cases/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

    private HttpClient ClientWith(string token)
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
