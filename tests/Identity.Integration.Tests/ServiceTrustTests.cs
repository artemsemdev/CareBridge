using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Hosting;
using Identity.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Identity.Integration.Tests;

/// <summary>
/// The security building block against real Keycloak tokens (#50): a service with <c>AddCareBridgeSecurity</c>, configured
/// as <c>WithCareBridgeIdentity</c> configures a context, downloads the realm's discovery document and keys, accepts the
/// token the BFF exchanged for its audience and authorizes it by the ADR-018 matrix. Tokens for another audience, and the
/// BFF's own login token, are refused. This proves the claim shapes the matrix tests mint match what Keycloak issues.
/// </summary>
public sealed class ServiceTrustTests(KeycloakRealmFixture realm) : IClassFixture<KeycloakRealmFixture>
{
    private const string Audience = "carebridge-care-management";

    public static TheoryData<string, string> PersonaLogins => KeycloakRealmTests.PersonaLogins;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task ExchangedToken_Persona_IsAuthorizedByTheMatrix(string userName, string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        var token = await ExchangedTokenAsync(userName, Audience);
        await using var service = await CareManagementService.StartAsync(await AuthorityAsync());
        using var client = service.CreateClient(token);

        using var read = await client.GetAsync(new Uri($"/cases/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);
        using var write = await client.PostAsync(new Uri("/cases", UriKind.Relative), content: null, CancellationToken);
        var actor = await client.GetFromJsonAsync<Actor>("/me", CancellationToken);

        read.StatusCode.ShouldBe(persona.IsGranted(Permissions.Cases.Read) ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        write.StatusCode.ShouldBe(persona.IsGranted(Permissions.Cases.Write) ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        actor.ShouldNotBeNull();
        actor.Subject.ShouldBe(persona.Subject);
        actor.Roles.ShouldBe([persona.Role]);
    }

    [IntegrationFact]
    public async Task ExchangedTokenForAnotherContext_Returns401()
    {
        var token = await ExchangedTokenAsync("cora", "carebridge-audit");
        await using var service = await CareManagementService.StartAsync(await AuthorityAsync());
        using var client = service.CreateClient(token);

        using var response = await client.GetAsync(new Uri("/me", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task BffLoginToken_Returns401()
    {
        // The token from the login is for the BFF itself (aud carebridge-bff), never for a context.
        var password = await realm.GetPasswordAsync("cora", CancellationToken);
        using var login = await realm.CreateLoginClientAsync(CancellationToken);
        var tokens = await login.SignInAsync("cora", password, CancellationToken);
        await using var service = await CareManagementService.StartAsync(await AuthorityAsync());
        using var client = service.CreateClient(tokens.AccessToken);

        using var response = await client.GetAsync(new Uri("/me", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private async Task<string> AuthorityAsync() =>
        await realm.Identity.Authority.GetValueAsync(CancellationToken) ?? throw new InvalidOperationException("No authority.");

    private async Task<string> ExchangedTokenAsync(string userName, string audience)
    {
        var password = await realm.GetPasswordAsync(userName, CancellationToken);
        using var login = await realm.CreateLoginClientAsync(CancellationToken);
        var tokens = await login.SignInAsync(userName, password, CancellationToken);
        return await login.ExchangeAsync(tokens.AccessToken, audience, CancellationToken);
    }

    /// <summary>An in-memory care-management service that trusts the realm, configured exactly as the AppHost would.</summary>
    private sealed class CareManagementService : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private CareManagementService(WebApplication app) => _app = app;

        public static async Task<CareManagementService> StartAsync(string authority)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CareBridge:Security:Authority"] = authority,
                ["CareBridge:Security:Audience"] = Audience,
                ["CareBridge:Security:AuthorizedParty"] = CareBridgeIdentityHostingExtensions.BffClientId,
                ["CareBridge:Security:AllowHttpMetadata"] = "true",
            });
            builder.AddCareBridgeSecurity();

            var app = builder.Build();
            app.UseCareBridgeSecurity();
            app.MapGet("/cases/{id:guid}", (Guid id) => Results.Ok()).RequirePermission(Permissions.Cases.Read);
            app.MapPost("/cases", () => Results.Ok()).RequirePermission(Permissions.Cases.Write);
            app.MapGet("/me", (ICurrentActor actor) => actor.GetRequiredActor()).RequirePermission(Permissions.Notifications.Inbox);

            await app.StartAsync(TestContext.Current.CancellationToken);
            return new CareManagementService(app);
        }

        public HttpClient CreateClient(string token)
        {
            var client = _app.GetTestClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }
}
