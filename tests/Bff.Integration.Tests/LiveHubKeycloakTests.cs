using System.Net;
using Bff.Integration.Tests.Infrastructure;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Integration.Tests;

/// <summary>
/// The authorization of the live hub (#81) with the real realm: each persona signs in through Keycloak's form, connects
/// to <c>/bff/hubs/live</c> with its session cookie, and is placed in its own user groups and its role's group only.
/// Pushes come through the dispatcher the Service Bus listener calls; who receives them follows the ADR-018 matrix.
/// </summary>
public sealed class LiveHubKeycloakTests(BffWithKeycloakFixture fixture) : IClassFixture<BffWithKeycloakFixture>
{
    private LiveEventDispatcher Dispatcher => fixture.Factory.Services.GetRequiredService<LiveEventDispatcher>();

    [IntegrationFact]
    public async Task AnAnonymousCaller_IsRefused()
    {
        await using var client = LiveHubClient.LongPolling(fixture.Factory.Server, BffWithKeycloakFixture.BffUrl, cookie: null);

        var failure = await Should.ThrowAsync<HttpRequestException>(client.StartAsync);

        failure.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [IntegrationTheory]
    [MemberData(nameof(BffKeycloakTests.PersonaLogins), MemberType = typeof(BffKeycloakTests))]
    public async Task APersona_Connects_AndIsPlacedInItsUserAndRoleGroupsOnly(string userName, string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        await using var client = await ConnectAsync(userName);
        var hub = fixture.Factory.Services.GetRequiredService<IHubContext<LiveHub>>();
        var ct = TestContext.Current.CancellationToken;

        // A marker to every role's group and to the persona's own groups; the user-id group is the last one sent.
        foreach (var role in Roles.All)
        {
            await hub.Clients.Group(LiveGroups.Role(role)).SendAsync(LiveMethods.TaskChanged, new { marker = LiveGroups.Role(role) }, ct);
        }

        await hub.Clients.Group(LiveGroups.User(persona.Subject)).SendAsync(LiveMethods.TaskChanged, new { marker = "user" }, ct);
        await hub.Clients.Group(LiveGroups.UserId(SubjectUserIds.FromSubject(persona.Subject))).SendAsync(LiveMethods.TaskChanged, new { marker = "user-id" }, ct);

        await client.WaitForAsync(message => message.Get("marker") == "user-id");
        client.Received.Select(message => message.Get("marker")).ShouldBe([LiveGroups.Role(persona.Role), "user", "user-id"]);
    }

    [IntegrationFact]
    public async Task AUser_ReceivesOnlyTheirOwnNotifications()
    {
        await using var cora = await ConnectAsync("cora");
        await using var drLee = await ConnectAsync("dr.lee");

        var forCora = LiveEvents.NotificationSent(Personas.Cora.Subject);
        var forDrLee = LiveEvents.NotificationSent(Personas.DrLee.Subject);
        await Dispatcher.DispatchAsync(forCora);
        await Dispatcher.DispatchAsync(forDrLee);

        (await cora.WaitForAsync(message => message.Method == LiveMethods.NotificationReceived))
            .Get("notificationId").ShouldBe(forCora.NotificationId.ToString());
        (await drLee.WaitForAsync(message => message.Method == LiveMethods.NotificationReceived))
            .Get("notificationId").ShouldBe(forDrLee.NotificationId.ToString());

        // Each sees only its own: Dr. Lee's arrived after Cora's was sent, so Cora's would have reached him first.
        cora.Received.ShouldHaveSingleItem();
        drLee.Received.ShouldHaveSingleItem();
    }

    [IntegrationFact]
    public async Task ARoleWithoutAlertsRead_ReceivesNoAlertPush()
    {
        RolePermissions.Grants(Roles.Auditor, Permissions.Alerts.Read).ShouldBeFalse("Ava's role does not read alerts");
        await using var ava = await ConnectAsync("ava");
        await using var omar = await ConnectAsync("omar");

        var raised = LiveEvents.AlertRaised(Monitoring.Contracts.AlertSeverity.Critical);
        await Dispatcher.DispatchAsync(raised);
        var marker = LiveEvents.NotificationSent(Personas.Ava.Subject);
        await Dispatcher.DispatchAsync(marker);

        (await omar.WaitForAsync(message => message.Method == LiveMethods.AlertChanged))
            .Get("alertId").ShouldBe(raised.AlertId.ToString());
        await ava.WaitForAsync(message => message.Get("notificationId") == marker.NotificationId.ToString());
        ava.Received.ShouldNotContain(message => message.Method == LiveMethods.AlertChanged);
    }

    private async Task<LiveHubClient> ConnectAsync(string userName)
    {
        using var session = await fixture.SignInAsync(userName);
        var client = LiveHubClient.LongPolling(fixture.Factory.Server, BffWithKeycloakFixture.BffUrl, LiveHubClient.SessionCookie(session.Callback));
        await client.StartAsync();
        return client;
    }
}
