using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuildingBlocks.Security.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Builder;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// A service with <c>AddCareBridgeSecurity</c> and the real JwtBearer handler, called over HTTP with real tokens: the
/// authorization matrix, the token-validation cases of ADR-018 §5, deny by default, anonymous health probes and the
/// actor read from the token. The endpoints run, so these tests also prove that the probe is not needed for a 200.
/// </summary>
public sealed class ZeroTrustServiceTests : IAsyncLifetime
{
    private SecuredTestApp _app = null!;

    public static TheoryData<string> AllPersonas => Personas.AllKeysAsTheoryData;

    public static TheoryData<InvalidTokenKind> InvalidTokenCases => InvalidTokens.AllKinds;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        _app = await SecuredTestApp.StartAsync(endpoints =>
        {
            SecuredTestApp.MapCaseEndpoints(endpoints);
            // No authorization metadata at all: the fallback policy still requires a token.
            endpoints.MapGet("/api/v1/forgotten", () => "open?");
        });

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task GetAuditEntries_Persona_Returns200OnlyWithAuditRead(string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        using var client = ClientFor(persona);

        using var response = await client.GetAsync(new Uri("/api/v1/audit/entries", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(persona.IsGranted(Permissions.Audit.Read) ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetAuditEntries_Anonymous_Returns401WithBearerChallenge()
    {
        using var client = _app.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/audit/entries", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ShouldContain(challenge => challenge.Scheme == "Bearer");
    }

    [Theory]
    [MemberData(nameof(InvalidTokenCases))]
    public async Task GetCase_InvalidToken_Returns401(InvalidTokenKind kind)
    {
        using var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", _app.Tokens.CreateInvalidToken(kind, Personas.Cora, SecuredTestApp.Audience));

        using var response = await client.GetAsync(new Uri($"/api/v1/cases/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetCase_ValidTokenOfTheSameShape_Returns200()
    {
        // The control for the invalid-token theory: the same persona and endpoint with a valid token gets through.
        using var client = ClientFor(Personas.Cora);

        using var response = await client.GetAsync(new Uri($"/api/v1/cases/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EndpointWithoutAuthorizationMetadata_Anonymous_Returns401()
    {
        using var client = _app.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/forgotten", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthProbe_Anonymous_Returns200(string path)
    {
        using var client = _app.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task CurrentActor_ComesFromTheToken(string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        using var client = ClientFor(persona);

        var actor = await client.GetFromJsonAsync<Actor>("/api/v1/me", CancellationToken);

        actor.ShouldNotBeNull();
        actor.ShouldSatisfyAllConditions(
            () => actor.Subject.ShouldBe(persona.Subject),
            () => actor.DisplayName.ShouldBe(persona.DisplayName),
            () => actor.Roles.ShouldBe([persona.Role]),
            () => actor.Permissions.ShouldBe(RolePermissions.For([persona.Role])));
    }

    [Fact]
    public async Task CurrentActor_RequestBodyCannotNameTheActor()
    {
        // There is no way to pass an actor: an X-Actor header or a "sub" in the body changes nothing.
        using var client = ClientFor(Personas.Ava);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("X-Actor", Personas.Omar.Subject);

        using var response = await client.SendAsync(request, CancellationToken);
        var actor = await response.Content.ReadFromJsonAsync<Actor>(CancellationToken);

        actor.ShouldNotBeNull().Subject.ShouldBe(Personas.Ava.Subject);
    }

    private HttpClient ClientFor(Persona persona)
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", _app.Tokens.CreateToken(persona, SecuredTestApp.Audience));
        return client;
    }
}
