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

    private const string MonitoringAudience = "carebridge-monitoring";

    public static TheoryData<string, string> PersonaLogins => KeycloakRealmTests.PersonaLogins;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task ExchangedToken_Persona_IsAuthorizedByTheMatrix(string userName, string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        var token = await ExchangedTokenAsync(userName, Audience);
        await using var service = await ContextService.StartAsync(await AuthorityAsync());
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
    public async Task ClientCredentialsToken_DeviceSimulator_MayRecordObservationsOnly_WhereTheServiceTrustsIt()
    {
        // #73: monitoring trusts the device simulator besides the BFF (TrustMachineClient in the AppHost). Its own token
        // records readings and reads nothing.
        var machineClient = MachineClients.DeviceSimulator;
        var token = await realm.GetClientCredentialsTokenAsync(machineClient.ClientId, CancellationToken);
        await using var service = await ContextService.StartAsync(await AuthorityAsync(), MonitoringAudience, machineClient.ClientId);
        using var client = service.CreateClient(token);

        using var record = await client.PostAsync(new Uri("/observations:batch", UriKind.Relative), content: null, CancellationToken);
        using var read = await client.GetAsync(new Uri($"/cases/{Guid.NewGuid()}/observations", UriKind.Relative), CancellationToken);
        using var cases = await client.GetAsync(new Uri($"/cases/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

        record.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        cases.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [IntegrationFact]
    public async Task ClientCredentialsToken_ServiceThatDoesNotTrustTheClient_Returns401()
    {
        // Care management trusts the BFF only; its audience is not even in the simulator's token.
        var token = await realm.GetClientCredentialsTokenAsync(MachineClients.DeviceSimulator.ClientId, CancellationToken);
        await using var service = await ContextService.StartAsync(await AuthorityAsync());
        using var client = service.CreateClient(token);

        using var response = await client.PostAsync(new Uri("/observations:batch", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task ClientCredentialsToken_MonitoringWithoutTheMachineClientTrust_Returns401()
    {
        // The right audience is not enough: a context that was not told to trust the client refuses its azp.
        var token = await realm.GetClientCredentialsTokenAsync(MachineClients.DeviceSimulator.ClientId, CancellationToken);
        await using var service = await ContextService.StartAsync(await AuthorityAsync(), MonitoringAudience);
        using var client = service.CreateClient(token);

        using var response = await client.PostAsync(new Uri("/observations:batch", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task ExchangedTokenForAnotherContext_Returns401()
    {
        var token = await ExchangedTokenAsync("cora", "carebridge-audit");
        await using var service = await ContextService.StartAsync(await AuthorityAsync());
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
        await using var service = await ContextService.StartAsync(await AuthorityAsync());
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

    /// <summary>
    /// An in-memory context service that trusts the realm, configured exactly as the AppHost would: care management by
    /// default, or another audience and the machine clients it trusts (#73).
    /// </summary>
    private sealed class ContextService : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private ContextService(WebApplication app) => _app = app;

        public static async Task<ContextService> StartAsync(string authority, string audience = Audience, params string[] machineClients)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CareBridge:Security:Authority"] = authority,
                ["CareBridge:Security:Audience"] = audience,
                ["CareBridge:Security:AuthorizedParty"] = CareBridgeIdentityHostingExtensions.BffClientId,
                ["CareBridge:Security:AllowHttpMetadata"] = "true",
            });
            for (var i = 0; i < machineClients.Length; i++)
            {
                builder.Configuration[$"CareBridge:Security:MachineClients:{i}"] = machineClients[i];
            }

            builder.AddCareBridgeSecurity();

            var app = builder.Build();
            app.UseCareBridgeSecurity();
            app.MapGet("/cases/{id:guid}", (Guid id) => Results.Ok()).RequirePermission(Permissions.Cases.Read);
            app.MapPost("/cases", () => Results.Ok()).RequirePermission(Permissions.Cases.Write);
            app.MapGet("/me", (ICurrentActor actor) => actor.GetRequiredActor()).RequirePermission(Permissions.Notifications.Inbox);
            app.MapPost("/observations:batch", () => Results.Ok()).RequirePermission(Permissions.Observations.Record);
            app.MapGet("/cases/{id:guid}/observations", (Guid id) => Results.Ok()).RequirePermission(Permissions.Observations.Read);

            await app.StartAsync(TestContext.Current.CancellationToken);
            return new ContextService(app);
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
