using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Notifications.Api.Features.Shared;
using Notifications.Api.Tests.Infrastructure;
using Alerts = Monitoring.Contracts;

namespace Notifications.Api.Tests.Features;

/// <summary>
/// The in-app inbox through the HTTP API: the caller's notifications only, newest first with a cursor, the unread
/// filter and count, marking one or all read. The collection's tests run one after another, so counting a persona's
/// inbox before and after a step is exact.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class InboxTests(NotificationsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_IsNewestFirst_InPages_WithACursor()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseIds = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var raised = InboxApi.Raised(Alerts.AlertSeverity.Low);
            await InboxApi.InvokeAsync(factory, raised);
            caseIds.Add(raised.CaseId);
        }

        var first = await InboxApi.ListAsync(cora, "pageSize=2");
        var second = await InboxApi.ListAsync(cora, $"pageSize=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");

        first.HasMore.ShouldBeTrue();
        first.Items.Count.ShouldBe(2);
        first.Items.Select(item => item.CaseId).ShouldBe([caseIds[2], caseIds[1]], "the newest first");
        second.Items[0].CaseId.ShouldBe(caseIds[0]);
        first.Items[0].CreatedAt.ShouldBeGreaterThanOrEqualTo(first.Items[1].CreatedAt);
        first.Items[1].CreatedAt.ShouldBeGreaterThanOrEqualTo(second.Items[0].CreatedAt);
        second.Items.Select(item => item.Id).ShouldNotContain(first.Items[0].Id);
        second.Items.Select(item => item.Id).ShouldNotContain(first.Items[1].Id);
    }

    [IntegrationTheory]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    [InlineData("unread=maybe", "unread")]
    public async Task List_WithAnInvalidParameter_IsAValidationProblem(string query, string parameter)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/notifications?{query}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain(parameter);
    }

    [IntegrationFact]
    public async Task UnreadFilterAndCount_FollowMarkRead_WhichIsIdempotent()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var before = await InboxApi.UnreadCountAsync(cora);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Medium);
        await InboxApi.InvokeAsync(factory, raised);
        var notification = (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();

        (await InboxApi.UnreadCountAsync(cora)).ShouldBe(before + 1);
        (await InboxApi.ListAsync(cora, "unread=true&pageSize=100")).Items.ShouldContain(item => item.Id == notification.Id);

        using var marked = await InboxApi.MarkReadAsync(cora, notification.Id);
        var read = await InboxApi.ReadAsync<NotificationResponse>(marked);
        using var again = await InboxApi.MarkReadAsync(cora, notification.Id);
        var readAgain = await InboxApi.ReadAsync<NotificationResponse>(again);

        read.IsRead.ShouldBeTrue();
        read.ReadAt.ShouldNotBeNull();
        readAgain.ReadAt.ShouldBe(read.ReadAt, "the first read time is kept");
        (await InboxApi.UnreadCountAsync(cora)).ShouldBe(before);
        (await InboxApi.ListAsync(cora, "unread=true&pageSize=100")).Items.ShouldNotContain(item => item.Id == notification.Id);
        (await InboxApi.ListAsync(cora, "unread=false&pageSize=100")).Items.ShouldContain(item => item.Id == notification.Id);
        using var get = await cora.GetAsync($"/api/v1/notifications/{notification.Id}", CancellationToken);
        (await InboxApi.ReadAsync<NotificationResponse>(get)).ShouldBe(read);
    }

    [IntegrationFact]
    public async Task MarkAllRead_MarksEveryUnreadNotificationOfTheCaller_OnlyTheirs_AndIsIdempotent()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var drLee = factory.CreateClient(Personas.DrLee);
        await InboxApi.InvokeAsync(factory, InboxApi.Raised(Alerts.AlertSeverity.Low));
        await InboxApi.InvokeAsync(factory, InboxApi.Raised(Alerts.AlertSeverity.Medium));
        await InboxApi.InvokeAsync(factory, InboxApi.Escalated());
        var unread = await InboxApi.UnreadCountAsync(cora);
        var drLeeUnread = await InboxApi.UnreadCountAsync(drLee);
        unread.ShouldBeGreaterThanOrEqualTo(2);
        drLeeUnread.ShouldBeGreaterThanOrEqualTo(1);

        (await InboxApi.MarkAllReadAsync(cora)).ShouldBe(unread);
        (await InboxApi.MarkAllReadAsync(cora)).ShouldBe(0);

        (await InboxApi.UnreadCountAsync(cora)).ShouldBe(0);
        (await InboxApi.UnreadCountAsync(drLee)).ShouldBe(drLeeUnread, "another user's notifications are not touched");
        (await InboxApi.ScalarAsync(
            factory.Database,
            "select count(*) from notifications where recipient_key = 'synthetic-persona-cora' and channel = 'InApp' and (read_at is null or updated_by is null)"))
            .ShouldBe(0, "every notification of Cora is read, with the audit columns set");
    }

    [IntegrationFact]
    public async Task AnotherUsersNotification_IsNotFound_ForEveryOperation()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var ava = factory.CreateClient(Personas.Ava);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.High);
        await InboxApi.InvokeAsync(factory, raised);
        var notification = (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();

        using var get = await ava.GetAsync($"/api/v1/notifications/{notification.Id}", CancellationToken);
        using var mark = await InboxApi.MarkReadAsync(ava, notification.Id);

        get.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        mark.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await InboxApi.OfCaseAsync(ava, raised.CaseId)).ShouldBeEmpty();
        (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem().IsRead.ShouldBeFalse();
    }

    [IntegrationFact]
    public async Task EmailNotifications_AreNeverInTheInbox()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);
        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));
        var emailId = Guid.Parse((await ScalarTextAsync($"select id::text from notifications where source_id = '{raised.AlertId}' and channel = 'Email'"))!);

        (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem().Id.ShouldNotBe(emailId);
        using var get = await cora.GetAsync($"/api/v1/notifications/{emailId}", CancellationToken);
        using var mark = await InboxApi.MarkReadAsync(cora, emailId);

        get.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        mark.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [IntegrationTheory]
    [InlineData("GET", "/api/v1/notifications/00000000-0000-0000-0000-000000000000")]
    [InlineData("POST", "/api/v1/notifications/00000000-0000-0000-0000-000000000000:markRead")]
    public async Task EmptyId_IsAValidationProblem(string method, string path)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [IntegrationFact]
    public async Task UnknownId_IsNotFound()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/notifications/{Guid.CreateVersion7()}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("does not exist in your inbox");
    }

    private async Task<string?> ScalarTextAsync(string sql)
    {
        await using var connection = await factory.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync(CancellationToken);
    }
}
