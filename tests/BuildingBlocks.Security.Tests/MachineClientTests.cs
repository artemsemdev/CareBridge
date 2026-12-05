using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuildingBlocks.Security.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Security.Authorization;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// Machine clients (ADR-018 §3, #73): a service that trusts the device simulator accepts its own client credentials token,
/// whose application role grants observations.record and nothing else; a service that does not trust it refuses the
/// token; and a token whose roles do not fit its caller is refused, so a persona role never reaches a machine client and
/// an application role never reaches a user.
/// </summary>
public sealed class MachineClientTests : IAsyncLifetime
{
    private static readonly MachineClient Simulator = MachineClients.DeviceSimulator;

    private SecuredTestApp _trusting = null!;
    private SecuredTestApp _notTrusting = null!;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _trusting = await SecuredTestApp.StartAsync(
            MapObservationEndpoints,
            trust: (web, tokens) => web.UseCareBridgeTestTokens(tokens, SecuredTestApp.Audience, [Simulator]));
        _notTrusting = await SecuredTestApp.StartAsync(MapObservationEndpoints);
    }

    public async ValueTask DisposeAsync()
    {
        await _trusting.DisposeAsync();
        await _notTrusting.DisposeAsync();
    }

    [Fact]
    public async Task RecordObservation_TrustedMachineClient_Returns200()
    {
        using var client = ClientWith(_trusting, _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience));

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReadObservation_TrustedMachineClient_Returns403()
    {
        // Least privilege: Observations.Ingest grants observations.record and nothing else, not even reading back.
        using var client = ClientWith(_trusting, _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience));

        using var response = await client.GetAsync(new Uri($"/api/v1/observations/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RecordObservation_TrustedMachineClientWithoutTheRole_Returns403()
    {
        using var client = ClientWith(_trusting, _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience, roles: []));

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RecordObservation_MachineClientTheServiceDoesNotTrust_Returns401()
    {
        using var client = ClientWith(_notTrusting, _notTrusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience));

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RecordObservation_UnknownClientWithTheApplicationRole_Returns401()
    {
        var token = _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience, authorizedParty: "carebridge-some-other-device");
        using var client = ClientWith(_trusting, token);

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RecordObservation_MachineClientWithAPersonaRole_Returns401()
    {
        var token = _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience, roles: [ApplicationRoles.ObservationsIngest, Roles.CareCoordinator]);
        using var client = ClientWith(_trusting, token);

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RecordObservation_UserTokenWithTheApplicationRole_Returns401()
    {
        // A BFF token (azp carebridge-bff) never carries an application role, whatever the identity provider is told.
        var token = _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience, authorizedParty: TestTokenIssuer.DefaultAuthorizedParty);
        using var client = ClientWith(_trusting, token);

        using var response = await client.PostAsync(new Uri("/api/v1/observations", UriKind.Relative), content: null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Persona_StillWorks_WhenTheServiceTrustsAMachineClient()
    {
        using var client = ClientWith(_trusting, _trusting.Tokens.CreateToken(Personas.Cora, SecuredTestApp.Audience));

        using var response = await client.GetAsync(new Uri($"/api/v1/observations/{Guid.NewGuid()}", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CurrentActor_OfAMachineClient_IsItsServiceAccount()
    {
        using var client = ClientWith(_trusting, _trusting.Tokens.CreateToken(Simulator, SecuredTestApp.Audience));

        var actor = await client.GetFromJsonAsync<Actor>("/api/v1/observations/actor", CancellationToken);

        actor.ShouldNotBeNull();
        actor.ShouldSatisfyAllConditions(
            () => actor.Subject.ShouldBe(Simulator.Subject),
            () => actor.DisplayName.ShouldBeNull(),
            () => actor.Roles.ShouldBe([ApplicationRoles.ObservationsIngest]),
            () => actor.Permissions.ShouldBe([Permissions.Observations.Record]));
    }

    [Fact]
    public async Task MatrixKit_MachineClientRows_PassForEveryEndpoint()
    {
        var matrix = new EndpointAuthorizationMatrix
        {
            { "POST", "/api/v1/observations", Permissions.Observations.Record },
            { "GET", "/api/v1/observations/{id:guid}", Permissions.Observations.Read },
            { "POST", "/api/v1/observations/actor", Permissions.Observations.Record },
        };
        using var client = _trusting.CreateMatrixClient();

        foreach (var endpoint in matrix)
        {
            await client.AssertMachineClientAsync(endpoint, Simulator, CancellationToken);
        }

        matrix.MachineClientCases(Simulator).Count.ShouldBe(3);
    }

    [Fact]
    public void ApplicationRoles_GrantOnlyWhatTheirClientNeeds_AndAreNoPersonaRole()
    {
        ApplicationRoles.All.ShouldBe([ApplicationRoles.ObservationsIngest, ApplicationRoles.SyntheticDataGenerate]);
        ApplicationRoles.All.ShouldAllBe(role => !Roles.All.Contains(role));
        ApplicationRolePermissions.ByRole.Keys.ShouldBe(ApplicationRoles.All, ignoreOrder: true);
        ApplicationRolePermissions.ByRole[ApplicationRoles.ObservationsIngest].ShouldBe([Permissions.Observations.Record]);
        ApplicationRolePermissions.Grants(ApplicationRoles.ObservationsIngest, Permissions.Observations.Read).ShouldBeFalse();

        // The synthetic data generator (#99) builds the demo through care management, monitoring and coordination; it
        // reads no observation and nothing of notifications, insights, audit or administration.
        ApplicationRolePermissions.ByRole[ApplicationRoles.SyntheticDataGenerate].ShouldBe(
            [
                Permissions.Cases.Read, Permissions.Cases.Write, Permissions.CarePlans.Read, Permissions.CarePlans.Write,
                Permissions.Observations.Record, Permissions.Alerts.Read, Permissions.Alerts.Triage,
                Permissions.Coordination.Read, Permissions.Coordination.Write, Permissions.Coordination.Assign,
            ],
            ignoreOrder: true);
        ApplicationRolePermissions.ByRole[ApplicationRoles.SyntheticDataGenerate].ShouldAllBe(
            permission => !permission.StartsWith("notifications.", StringComparison.Ordinal)
                && !permission.StartsWith("insights.", StringComparison.Ordinal)
                && !permission.StartsWith("audit.", StringComparison.Ordinal)
                && !permission.StartsWith("admin.", StringComparison.Ordinal)
                && permission != Permissions.Observations.Read);
        ApplicationRolePermissions.Grants(Roles.CareCoordinator, Permissions.Observations.Record).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => ApplicationRolePermissions.RolesWith("observations.delete"));
    }

    [Fact]
    public void PermissionPolicies_RolesGranting_ArePersonaRolesThenApplicationRoles()
    {
        PermissionPolicies.RolesGranting(Permissions.Observations.Record)
            .ShouldBe([Roles.CareCoordinator, Roles.Clinician, ApplicationRoles.ObservationsIngest, ApplicationRoles.SyntheticDataGenerate]);
        PermissionPolicies.RolesGranting(Permissions.Observations.Read).ShouldBe(RolePermissions.RolesWith(Permissions.Observations.Read));
    }

    private static void MapObservationEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/observations", () => Results.Ok()).RequirePermission(Permissions.Observations.Record);
        endpoints.MapGet("/api/v1/observations/{id:guid}", (Guid id) => Results.Ok(new { id })).RequirePermission(Permissions.Observations.Read);
        endpoints.MapMethods("/api/v1/observations/actor", ["GET", "POST"], (ICurrentActor actor) => Results.Ok(actor.Actor))
            .RequirePermission(Permissions.Observations.Record);
    }

    private static HttpClient ClientWith(SecuredTestApp app, string token)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
