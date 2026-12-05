using System.Net;
using System.Text.Json;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Hosting;
using Identity.Integration.Tests.Infrastructure;

namespace Identity.Integration.Tests;

/// <summary>
/// The acceptance criteria of #48 against a running Keycloak with the realm file: the realm imports, every persona
/// signs in through the authorization code flow with PKCE and receives exactly its ADR-018 role in the <c>roles</c>
/// claim, the BFF exchanges a persona's token for one token per context audience, and the flows the BFF must not use
/// are refused.
/// </summary>
public sealed class KeycloakRealmTests(KeycloakRealmFixture realm) : IClassFixture<KeycloakRealmFixture>
{
    /// <summary>Gets the Keycloak user name of each persona and its key in the <see cref="Personas"/> Object Mother.</summary>
    /// <remarks>Also used by <see cref="ServiceTrustTests"/>.</remarks>
    public static TheoryData<string, string> PersonaLogins => new()
    {
        { "cora", Personas.Cora.Key },
        { "dr.lee", Personas.DrLee.Key },
        { "omar", Personas.Omar.Key },
        { "ava", Personas.Ava.Key },
    };

    /// <summary>Gets the context audiences of the realm.</summary>
    public static TheoryData<string> Audiences => [.. CareBridgeIdentityHostingExtensions.Audiences];

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task SignIn_Persona_AccessTokenCarriesExactlyItsRoleAndIdentity(string userName, string personaKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var persona = Personas.ByKey(personaKey);
        var password = await realm.GetPasswordAsync(userName, ct);
        using var client = await realm.CreateLoginClientAsync(ct);

        var tokens = await client.SignInAsync(userName, password, ct);

        var claims = JwtClaims.Parse(tokens.AccessToken);
        claims.ShouldSatisfyAllConditions(
            () => claims.GetStrings(CareBridgeClaimTypes.Roles).ShouldBe([persona.Role]),
            () => claims.GetString(CareBridgeClaimTypes.Subject).ShouldBe(persona.Subject),
            () => claims.GetString(CareBridgeClaimTypes.Name).ShouldBe(persona.DisplayName),
            () => claims.GetString(CareBridgeClaimTypes.AuthorizedParty).ShouldBe(CareBridgeIdentityHostingExtensions.BffClientId),
            () => claims.GetString("email").ShouldBe(persona.Email));
    }

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task SignIn_Persona_IdTokenCarriesTheDisplayClaims(string userName, string personaKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var persona = Personas.ByKey(personaKey);
        var password = await realm.GetPasswordAsync(userName, ct);
        using var client = await realm.CreateLoginClientAsync(ct);

        var tokens = await client.SignInAsync(userName, password, ct);

        var claims = JwtClaims.Parse(tokens.IdToken.ShouldNotBeNull());
        claims.ShouldSatisfyAllConditions(
            () => claims.GetStrings(CareBridgeClaimTypes.Roles).ShouldBe([persona.Role]),
            () => claims.GetString(CareBridgeClaimTypes.Subject).ShouldBe(persona.Subject),
            () => claims.GetString(CareBridgeClaimTypes.Name).ShouldBe(persona.DisplayName),
            () => claims.GetStrings(CareBridgeClaimTypes.Audience).ShouldBe([CareBridgeIdentityHostingExtensions.BffClientId]));
    }

    [IntegrationFact]
    public async Task SignIn_AccessToken_IsForTheBffOnlyAndForNoContext()
    {
        var ct = TestContext.Current.CancellationToken;
        var password = await realm.GetPasswordAsync("cora", ct);
        using var client = await realm.CreateLoginClientAsync(ct);

        var tokens = await client.SignInAsync("cora", password, ct);

        JwtClaims.Parse(tokens.AccessToken).GetStrings(CareBridgeClaimTypes.Audience)
            .ShouldBe([CareBridgeIdentityHostingExtensions.BffClientId]);
    }

    [IntegrationTheory]
    [MemberData(nameof(Audiences))]
    public async Task Exchange_PersonaToken_YieldsATokenForExactlyThatAudience(string audience)
    {
        var ct = TestContext.Current.CancellationToken;
        var persona = Personas.DrLee;
        var password = await realm.GetPasswordAsync("dr.lee", ct);
        using var client = await realm.CreateLoginClientAsync(ct);
        var tokens = await client.SignInAsync("dr.lee", password, ct);

        var exchanged = await client.ExchangeAsync(tokens.AccessToken, audience, ct);

        var claims = JwtClaims.Parse(exchanged);
        claims.ShouldSatisfyAllConditions(
            () => claims.GetStrings(CareBridgeClaimTypes.Audience).ShouldBe([audience]),
            () => claims.GetString(CareBridgeClaimTypes.AuthorizedParty).ShouldBe(CareBridgeIdentityHostingExtensions.BffClientId),
            () => claims.GetString(CareBridgeClaimTypes.Subject).ShouldBe(persona.Subject),
            () => claims.GetString(CareBridgeClaimTypes.Name).ShouldBe(persona.DisplayName),
            () => claims.GetStrings(CareBridgeClaimTypes.Roles).ShouldBe([persona.Role]));
    }

    [IntegrationFact]
    public async Task SubmitCredentials_WrongPassword_ShowsTheLoginFormAgainWithoutACode()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = await realm.CreateLoginClientAsync(ct);

        using var response = await client.SubmitCredentialsAsync(
            "cora", "not-the-password", codeChallenge: "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", state: "wrong-password", ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            () => response.Headers.Location.ShouldBeNull(),
            () => body.ShouldContain("Invalid username or password."));
    }

    [IntegrationFact]
    public async Task ClientCredentials_DeviceSimulator_TokenCarriesOnlyObservationsIngestForMonitoring()
    {
        // #73: the device simulator's own identity, least privilege: one application role, one audience, no persona.
        var ct = TestContext.Current.CancellationToken;
        var machineClient = MachineClients.DeviceSimulator;

        var token = await realm.GetClientCredentialsTokenAsync(CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId, ct);

        var claims = JwtClaims.Parse(token);
        claims.ShouldSatisfyAllConditions(
            () => claims.GetStrings(CareBridgeClaimTypes.Roles).ShouldBe([ApplicationRoles.ObservationsIngest]),
            () => claims.GetStrings(CareBridgeClaimTypes.Audience).ShouldBe([machineClient.Audience]),
            () => claims.GetString(CareBridgeClaimTypes.AuthorizedParty).ShouldBe(machineClient.ClientId),
            () => claims.GetString(CareBridgeClaimTypes.Subject).ShouldBe(machineClient.Subject),
            () => claims.GetString(CareBridgeClaimTypes.Name).ShouldBeNull(),
            () => claims.GetString("email").ShouldBeNull());
    }

    [IntegrationTheory]
    [InlineData("carebridge-care-management")]
    [InlineData("carebridge-monitoring")]
    [InlineData("carebridge-coordination")]
    public async Task ClientCredentials_SyntheticData_TokenPerAudienceCarriesOnlySyntheticDataGenerate(string audience)
    {
        // #99: the synthetic data generator asks for one audience at a time; each token is good for that context only.
        var ct = TestContext.Current.CancellationToken;
        var machineClient = MachineClients.SyntheticData;

        var token = await realm.GetClientCredentialsTokenAsync(machineClient.ClientId, ct, scope: audience);

        var claims = JwtClaims.Parse(token);
        claims.ShouldSatisfyAllConditions(
            () => claims.GetStrings(CareBridgeClaimTypes.Roles).Distinct().ShouldBe([ApplicationRoles.SyntheticDataGenerate]),
            () => claims.GetStrings(CareBridgeClaimTypes.Audience).ShouldBe([audience]),
            () => claims.GetString(CareBridgeClaimTypes.AuthorizedParty).ShouldBe(machineClient.ClientId),
            () => claims.GetString(CareBridgeClaimTypes.Subject).ShouldBe(machineClient.Subject),
            () => claims.GetString(CareBridgeClaimTypes.Name).ShouldBeNull());
    }

    [IntegrationFact]
    public async Task ClientCredentials_WrongSecret_IsRefused()
    {
        var ct = TestContext.Current.CancellationToken;

        using var response = await realm.RequestClientCredentialsAsync(
            CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId, ct, clientSecret: "not-the-secret");

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized),
            () => error.RootElement.GetProperty("error").GetString().ShouldBe("unauthorized_client"));
    }

    [IntegrationFact]
    public async Task ClientCredentials_Bff_IsRefused()
    {
        // The BFF has no service account: it only ever acts for a signed-in user.
        var ct = TestContext.Current.CancellationToken;
        var bffSecret = await realm.Identity.BffClientSecret.Resource.GetValueAsync(ct);

        using var response = await realm.RequestClientCredentialsAsync(CareBridgeIdentityHostingExtensions.BffClientId, ct, clientSecret: bffSecret);

        response.IsSuccessStatusCode.ShouldBeFalse();
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task PasswordGrant_CorrectPassword_IsRefused()
    {
        var ct = TestContext.Current.CancellationToken;
        var password = await realm.GetPasswordAsync("cora", ct);
        using var client = await realm.CreateLoginClientAsync(ct);

        using var response = await client.RequestPasswordGrantAsync("cora", password, ct);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            () => error.RootElement.GetProperty("error").GetString().ShouldBe("unauthorized_client"));
    }

    [IntegrationFact]
    public async Task Authorize_WithoutPkce_RedirectsBackWithInvalidRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = await realm.CreateLoginClientAsync(ct);

        using var response = await client.AuthorizeAsync(new Dictionary<string, string> { ["state"] = "no-pkce" }, ct);

        var location = response.Headers.Location.ShouldNotBeNull();
        response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.Found),
            () => location.GetLeftPart(UriPartial.Path).ShouldBe(new Uri(KeycloakRealmFixture.BffUrl, "/signin-oidc").ToString()),
            () => location.Query.ShouldContain("error=invalid_request"));
    }
}
