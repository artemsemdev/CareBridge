using System.Net;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Tests;

/// <summary>
/// The live hub (#81) in the real BFF host, against the fake identity provider: the session and the anti-forgery rules
/// of <c>/bff</c> on its negotiate, long-polling and WebSocket requests, the groups a connection joins, and pushes that
/// reach exactly their groups. The events go through the dispatcher that the Service Bus listener calls.
/// </summary>
public sealed class LiveHubTests(BffHost host) : IClassFixture<BffHost>
{
    private static readonly string SameOrigin = BffFactory.BaseAddress.GetLeftPart(UriPartial.Authority);

    private LiveEventDispatcher Dispatcher => host.Factory.Services.GetRequiredService<LiveEventDispatcher>();

    [Fact]
    public async Task Negotiate_WithoutASession_Is401()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, $"{BffPaths.LiveHub}/negotiate?negotiateVersion=1");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnAnonymousClient_CannotConnect()
    {
        await using var client = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, cookie: null);

        var failure = await Should.ThrowAsync<HttpRequestException>(client.StartAsync);

        failure.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Negotiate_WithoutTheCsrfHeader_Is401_EvenWithASession()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        await using var client = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(session.Callback), csrf: false);

        var failure = await Should.ThrowAsync<HttpRequestException>(client.StartAsync);

        failure.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ASignedInUser_ConnectsWithLongPolling_AndGetsThePushesOfItsGroups()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        await using var client = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(session.Callback));
        await client.StartAsync();
        var hub = host.Factory.Services.GetRequiredService<IHubContext<LiveHub>>();

        // One push to each group Cora's connection joined, and one to a group it did not.
        await hub.Clients.Group(LiveGroups.Role(Roles.Auditor)).SendAsync(LiveMethods.TaskChanged, new { marker = "auditor" }, TestContext.Current.CancellationToken);
        foreach (var group in LiveGroups.For(Personas.Cora.ToPrincipal()))
        {
            await hub.Clients.Group(group).SendAsync(LiveMethods.TaskChanged, new { marker = group }, TestContext.Current.CancellationToken);
        }

        var last = $"role:{Roles.CareCoordinator}";
        await client.WaitForAsync(message => message.Get("marker") == last);
        client.Received.Select(message => message.Get("marker")).ShouldBe(
        [
            $"user:{Personas.Cora.Subject}",
            $"user-id:{SubjectUserIds.FromSubject(Personas.Cora.Subject):D}",
            last,
        ]);
    }

    [Fact]
    public async Task AWebSocket_FromTheBffsOwnOrigin_Connects()
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        await using var client = LiveHubClient.WebSocket(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(session.Callback), SameOrigin);
        await client.StartAsync();

        var raised = LiveEvents.AlertRaised();
        (await Dispatcher.DispatchAsync(raised)).ShouldBe(1);

        var push = await client.WaitForAsync(message => message.Method == LiveMethods.AlertChanged);
        push.Get("alertId").ShouldBe(raised.AlertId.ToString());
    }

    [Theory]
    [InlineData("https://attacker.example")]
    [InlineData("http://bff.carebridge.test")]
    [InlineData(null)]
    public async Task AWebSocket_FromAnotherOrigin_OrWithoutOne_IsRefused(string? origin)
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        await using var client = LiveHubClient.WebSocket(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(session.Callback), origin);

        // The negotiate request passed (it carries X-CSRF); the upgrade did not, so no transport is left.
        await Should.ThrowAsync<Exception>(client.StartAsync);
        client.Connection.State.ShouldBe(HubConnectionState.Disconnected);
    }

    [Fact]
    public async Task ACrossOriginUpgrade_Is403_BeforeAnyConnectionIsLookedUp()
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        var client = host.Factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers.Cookie = LiveHubClient.SessionCookie(session.Callback);
            request.Headers.Origin = "https://attacker.example";
        };

        var failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            client.ConnectAsync(new Uri(BffFactory.BaseAddress, $"{BffPaths.LiveHub}?id=unknown"), TestContext.Current.CancellationToken));

        failure.Message.ShouldContain("403");
    }

    [Fact]
    public async Task AClient_CannotInvokeAnything()
    {
        using var session = await host.Factory.SignInAsync(Personas.Omar);
        await using var client = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(session.Callback));
        await client.StartAsync();

        await Should.ThrowAsync<HubException>(() => client.Connection.InvokeAsync("SendToGroup", "role:Auditor", "hello", TestContext.Current.CancellationToken));
        await Should.ThrowAsync<HubException>(() => client.Connection.InvokeAsync("OnConnectedAsync", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnAlert_ReachesARoleWithAlertsRead_ButNotTheAuditor()
    {
        using var cora = await host.Factory.SignInAsync(Personas.Cora);
        using var ava = await host.Factory.SignInAsync(Personas.Ava);
        await using var coraClient = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(cora.Callback));
        await using var avaClient = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(ava.Callback));
        await coraClient.StartAsync();
        await avaClient.StartAsync();

        var raised = LiveEvents.AlertRaised(Monitoring.Contracts.AlertSeverity.Critical);
        await Dispatcher.DispatchAsync(raised);
        // A notification to Ava after the alert: pushes reach a connection in order, so once it has arrived, the alert
        // would have arrived before it.
        var marker = LiveEvents.NotificationSent(Personas.Ava.Subject);
        await Dispatcher.DispatchAsync(marker);

        var alert = await coraClient.WaitForAsync(message => message.Method == LiveMethods.AlertChanged);
        alert.Payload.GetRawText().ShouldBe(
            $$"""{"change":"raised","alertId":"{{raised.AlertId}}","caseId":"{{raised.CaseId}}","severity":"critical","observationId":"{{raised.ObservationId}}"}""");
        await avaClient.WaitForAsync(message => message.Get("notificationId") == marker.NotificationId.ToString());
        avaClient.Received.ShouldNotContain(message => message.Method == LiveMethods.AlertChanged);
    }

    [Fact]
    public async Task ANotification_ReachesItsRecipientOnly_WithoutNullFields()
    {
        using var cora = await host.Factory.SignInAsync(Personas.Cora);
        using var drLee = await host.Factory.SignInAsync(Personas.DrLee);
        await using var coraClient = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(cora.Callback));
        await using var drLeeClient = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(drLee.Callback));
        await coraClient.StartAsync();
        await drLeeClient.StartAsync();

        var forCora = new Notifications.Contracts.NotificationSent(
            Guid.NewGuid(), Notifications.Contracts.NotificationChannel.InApp, Personas.Cora.Subject, "alert-raised", DateTimeOffset.UtcNow);
        var forDrLee = LiveEvents.NotificationSent(Personas.DrLee.Subject);
        await Dispatcher.DispatchAsync(forCora);
        await Dispatcher.DispatchAsync(forDrLee);

        var received = await coraClient.WaitForAsync(message => message.Method == LiveMethods.NotificationReceived);
        received.Payload.GetRawText().ShouldBe($$"""{"notificationId":"{{forCora.NotificationId}}"}""");
        await drLeeClient.WaitForAsync(message => message.Get("notificationId") == forDrLee.NotificationId.ToString());
        drLeeClient.Received.ShouldHaveSingleItem();
        coraClient.Received.ShouldNotContain(message => message.Get("notificationId") == forDrLee.NotificationId.ToString());
    }

    [Fact]
    public async Task ATaskAssignment_ReachesTheAssignee_AsAssignedToThem()
    {
        using var cora = await host.Factory.SignInAsync(Personas.Cora);
        await using var client = LiveHubClient.LongPolling(host.Factory.Server, BffFactory.BaseAddress, LiveHubClient.SessionCookie(cora.Callback));
        await client.StartAsync();

        var assigned = LiveEvents.TaskAssigned(SubjectUserIds.FromSubject(Personas.Cora.Subject));
        await Dispatcher.DispatchAsync(assigned);

        await client.WaitForAsync(message => message.Get("assignedToYou") == "True" || message.Get("assignedToYou") == "true");
        client.Received.Where(message => message.Method == LiveMethods.TaskChanged).Count().ShouldBe(2, "the coordinator's role copy and the assignee's own");
    }

    [Fact]
    public async Task Negotiate_OffersWebSocketsAndLongPolling_ButNotServerSentEvents()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.SendApiAsync(HttpMethod.Post, $"{BffPaths.LiveHub}/negotiate?negotiateVersion=1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var negotiation = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        negotiation.RootElement.GetProperty("availableTransports").EnumerateArray()
            .Select(transport => transport.GetProperty("transport").GetString())
            .ShouldBe(["WebSockets", "LongPolling"], ignoreOrder: true);
    }
}
