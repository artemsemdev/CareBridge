using System.Security.Claims;
using System.Text.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Coordination.Contracts;
using Monitoring.Contracts;
using Notifications.Contracts;

namespace Bff.Tests;

/// <summary>
/// The event → group routing of the live hub (#81), on the contexts' real contracts serialized as on the wire: who
/// receives each event (computed from the ADR-018 matrix, never a role list), and the PHI-free payload.
/// </summary>
public sealed class LiveEventRouterTests
{
    /// <summary>Gets each consumed event type and the BFF's topic constant for it.</summary>
    public static TheoryData<Type, string> Topics => new()
    {
        { typeof(AlertRaised), LiveEventTopics.AlertRaised },
        { typeof(AlertAcknowledged), LiveEventTopics.AlertAcknowledged },
        { typeof(AlertResolved), LiveEventTopics.AlertResolved },
        { typeof(AlertEscalated), LiveEventTopics.AlertEscalated },
        { typeof(NotificationSent), LiveEventTopics.NotificationSent },
        { typeof(TaskCreated), LiveEventTopics.TaskCreated },
        { typeof(TaskAssigned), LiveEventTopics.TaskAssigned },
        { typeof(TaskStatusChanged), LiveEventTopics.TaskStatusChanged },
    };

    private static IReadOnlyList<string> AlertReaders => [.. RolePermissions.RolesWith(Permissions.Alerts.Read).Select(LiveGroups.Role)];

    private static IReadOnlyList<string> TaskReaders => [.. RolePermissions.RolesWith(Permissions.Coordination.Read).Select(LiveGroups.Role)];

    [Theory]
    [MemberData(nameof(Topics))]
    public void EveryTopic_IsTheContractsVersionedMessageTypeName(Type eventType, string topic)
    {
        LiveEvents.TopicOf(eventType).ShouldBe(topic);
        LiveEventTopics.All.ShouldContain(topic);
    }

    [Fact]
    public void TheBff_ListensOnExactlyTheEightTopics()
    {
        LiveEventTopics.All.Count.ShouldBe(8);
        LiveEventTopics.All.ShouldBeUnique();
    }

    [Fact]
    public void AnAlertRaised_GoesToTheRolesWithAlertsRead_WithIdsAndTheApiSeverity()
    {
        var raised = LiveEvents.AlertRaised(AlertSeverity.Critical);

        var push = LiveEventRouter.Route(LiveEventTopics.AlertRaised, LiveEvents.Body(raised)).ShouldHaveSingleItem();

        push.Method.ShouldBe(LiveMethods.AlertChanged);
        push.Groups.ShouldBe(AlertReaders);
        push.Groups.ShouldBe([LiveGroups.Role(Roles.CareCoordinator), LiveGroups.Role(Roles.Clinician), LiveGroups.Role(Roles.OpsManager)]);
        push.Groups.ShouldNotContain(LiveGroups.Role(Roles.Auditor));
        push.Payload.ShouldBe(new AlertChangedPush("raised", raised.AlertId, raised.CaseId, "critical", raised.ObservationId));
    }

    [Theory]
    [InlineData(LiveEventTopics.AlertAcknowledged, "acknowledged")]
    [InlineData(LiveEventTopics.AlertResolved, "resolved")]
    [InlineData(LiveEventTopics.AlertEscalated, "escalated")]
    public void EveryOtherAlertChange_GoesToTheSameRoles_WithoutAnObservation(string topic, string change)
    {
        var alertId = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        CareBridge.BuildingBlocks.Contracts.IIntegrationEvent @event = topic switch
        {
            LiveEventTopics.AlertAcknowledged => new AlertAcknowledged(alertId, caseId, AlertType.Trend, AlertSeverity.Medium, now, now),
            LiveEventTopics.AlertResolved => new AlertResolved(alertId, caseId, AlertType.Trend, AlertSeverity.Medium, now, now),
            _ => new AlertEscalated(alertId, caseId, AlertType.Trend, AlertSeverity.Medium, now, now),
        };

        var push = LiveEventRouter.Route(topic, LiveEvents.Body(@event)).ShouldHaveSingleItem();

        push.Groups.ShouldBe(AlertReaders);
        push.Payload.ShouldBe(new AlertChangedPush(change, alertId, caseId, "medium"));
    }

    [Fact]
    public void AnInAppNotification_GoesToItsRecipientOnly()
    {
        var sent = LiveEvents.NotificationSent(Personas.Cora.Subject);

        var push = LiveEventRouter.Route(LiveEventTopics.NotificationSent, LiveEvents.Body(sent)).ShouldHaveSingleItem();

        push.Method.ShouldBe(LiveMethods.NotificationReceived);
        push.Groups.ShouldBe([LiveGroups.User(Personas.Cora.Subject)]);
        push.Payload.ShouldBe(new NotificationReceivedPush(sent.NotificationId, sent.AlertId, sent.CaseId));
    }

    [Fact]
    public void AnEmailNotification_IsNotPushed()
    {
        var sent = LiveEvents.NotificationSent(Personas.Cora.Subject, NotificationChannel.Email);

        LiveEventRouter.Route(LiveEventTopics.NotificationSent, LiveEvents.Body(sent)).ShouldBeEmpty();
    }

    [Fact]
    public void ATaskCreated_GoesToTheRolesWithCoordinationRead()
    {
        var created = new TaskCreated(Guid.NewGuid(), Guid.NewGuid(), "alert-follow-up", TaskPriority.High, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, AlertId: Guid.NewGuid());

        var push = LiveEventRouter.Route(LiveEventTopics.TaskCreated, LiveEvents.Body(created)).ShouldHaveSingleItem();

        push.Method.ShouldBe(LiveMethods.TaskChanged);
        push.Groups.ShouldBe(TaskReaders);
        push.Groups.ShouldNotContain(LiveGroups.Role(Roles.Auditor));
        push.Payload.ShouldBe(new TaskChangedPush("created", created.TaskId, created.CaseId, Priority: "high"));
    }

    [Fact]
    public void ATaskStatusChange_CarriesTheApiStatus()
    {
        var changed = new TaskStatusChanged(Guid.NewGuid(), Guid.NewGuid(), CareTaskStatus.InProgress, CareTaskStatus.Open, DateTimeOffset.UtcNow);

        var push = LiveEventRouter.Route(LiveEventTopics.TaskStatusChanged, LiveEvents.Body(changed)).ShouldHaveSingleItem();

        push.Groups.ShouldBe(TaskReaders);
        push.Payload.ShouldBe(new TaskChangedPush("statusChanged", changed.TaskId, changed.CaseId, Status: "inProgress"));
    }

    [Fact]
    public void ATaskAssignment_GoesToTheTaskReaders_AndToTheAssigneeByUserId()
    {
        var assignee = SubjectUserIds.FromSubject(Personas.Cora.Subject);
        var assigned = LiveEvents.TaskAssigned(assignee);

        var pushes = LiveEventRouter.Route(LiveEventTopics.TaskAssigned, LiveEvents.Body(assigned));

        pushes.Count.ShouldBe(2);
        pushes[0].Groups.ShouldBe(TaskReaders);
        pushes[0].Payload.ShouldBe(new TaskChangedPush("assigned", assigned.TaskId, assigned.CaseId, Priority: "urgent"));
        pushes[1].Groups.ShouldBe([LiveGroups.UserId(assignee)]);
        pushes[1].Payload.ShouldBe(new TaskChangedPush("assigned", assigned.TaskId, assigned.CaseId, Priority: "urgent", AssignedToYou: true));
    }

    [Fact]
    public void ATopicTheBffDoesNotPush_HasNoPushes() =>
        LiveEventRouter.Route("carebridge.care-management.case-opened.v1", BinaryData.FromString("{}")).ShouldBeEmpty();

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"alertId":"7c4b1a52-1f0e-4f55-9b1e-0f1d2c3b4a59","caseId":"not-a-guid","severity":"High"}""")]
    [InlineData("null")]
    public void AMalformedBody_Throws(string body) =>
        Should.Throw<JsonException>(() => LiveEventRouter.Route(LiveEventTopics.AlertRaised, BinaryData.FromString(body)));

    [Fact]
    public void FieldsTheBffDoesNotRead_AreIgnored()
    {
        var body = BinaryData.FromString(
            """{"alertId":"7c4b1a52-1f0e-4f55-9b1e-0f1d2c3b4a59","caseId":"0b8e6f4e-5d2c-4a1b-9e3f-2a1b0c9d8e7f","severity":"Low","futureField":{"x":1}}""");

        var push = LiveEventRouter.Route(LiveEventTopics.AlertRaised, body).ShouldHaveSingleItem();

        push.Payload.ShouldBeOfType<AlertChangedPush>().Severity.ShouldBe("low");
    }

    [Fact]
    public void ASignedInUser_JoinsTheUserGroup_TheUserIdGroup_AndItsRoleGroups()
    {
        var groups = LiveGroups.For(Personas.DrLee.ToPrincipal());

        groups.ShouldBe(
        [
            $"user:{Personas.DrLee.Subject}",
            $"user-id:{SubjectUserIds.FromSubject(Personas.DrLee.Subject):D}",
            "role:Clinician",
        ]);
    }

    [Fact]
    public void AnUnknownRole_JoinsNoGroup()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(BffClaimTypes.Subject, "synthetic-x"), new Claim(BffClaimTypes.Roles, "Admin"), new Claim(BffClaimTypes.Roles, Roles.Auditor)],
            "test"));

        LiveGroups.For(principal).ShouldBe(["user:synthetic-x", $"user-id:{SubjectUserIds.FromSubject("synthetic-x"):D}", "role:Auditor"]);
    }

    [Fact]
    public void AnAnonymousPrincipal_JoinsNoGroup() =>
        LiveGroups.For(new ClaimsPrincipal(new ClaimsIdentity())).ShouldBeEmpty();
}
