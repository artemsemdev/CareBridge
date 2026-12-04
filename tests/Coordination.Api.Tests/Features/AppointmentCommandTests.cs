using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.Shared;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.Appointments;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// The appointment lifecycle over HTTP: <c>:book</c>, <c>:complete</c>, <c>:cancel</c> and <c>:markNoShow</c>, under
/// optimistic concurrency (<c>428</c> without <c>If-Match</c>, <c>412</c> when stale), with <c>409</c> for a move the status
/// does not allow or a booking after the start, the events each publishes through the outbox, and the missed-appointment
/// check a booking schedules in Wolverine's durable inbox.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class AppointmentCommandTests(CoordinationApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> Methods => ["book", "complete", "cancel", "markNoShow"];

    [IntegrationFact]
    public async Task Book_RecordsWhoAndWhen_PublishesBooked_AndSchedulesTheMissedCheck()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var milestoneId = Guid.CreateVersion7();
        var proposed = await AppointmentApi.CreateAsync(cora, AppointmentApi.NewAppointment(Guid.CreateVersion7(), milestoneId: milestoneId));

        var (booked, session) = await factory.TrackAsync(() => AppointmentApi.ChangedAsync(cora, proposed, "book"));

        booked.ShouldSatisfyAllConditions(
            () => booked.Status.ShouldBe(AppointmentStatus.Booked),
            () => booked.BookedBy.ShouldBe(Personas.Cora.Subject),
            () => booked.BookedAt.ShouldNotBeNull(),
            () => booked.MissedAfter.ShouldBe(proposed.ScheduledAt + MissedAppointmentPolicy.Default.GracePeriod, "the default grace period"),
            () => booked.Overdue.ShouldBeFalse(),
            () => booked.Etag.ShouldNotBe(proposed.Etag));
        session.SentEvents().ShouldBe(
            [
                new Published.AppointmentStatusChanged(proposed.Id, proposed.CaseId, Published.AppointmentStatus.Booked, Published.AppointmentStatus.Proposed, booked.BookedAt!.Value),
                new Published.AppointmentBooked(proposed.Id, proposed.CaseId, Published.AppointmentType.FollowUp, proposed.ScheduledAt, 30, booked.BookedAt!.Value, milestoneId),
            ],
            ignoreOrder: true);
        (await AppointmentApi.ScheduledCheckAsync(factory.Database, proposed.Id)).ShouldBe(booked.MissedAfter);
        (await AppointmentApi.GetAsync(cora, proposed.Id)).ShouldBeEquivalentTo(booked);
    }

    [IntegrationFact]
    public async Task Complete_PublishesAppointmentCompleted_WithTheMilestone()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var milestoneId = Guid.CreateVersion7();
        var booked = await AppointmentApi.ChangedAsync(
            cora, await AppointmentApi.CreateAsync(cora, AppointmentApi.NewAppointment(Guid.CreateVersion7(), type: "specialist", milestoneId: milestoneId)), "book");

        var (completed, session) = await factory.TrackAsync(() => AppointmentApi.ChangedAsync(cora, booked, "complete"));

        completed.Status.ShouldBe(AppointmentStatus.Completed);
        completed.CompletedBy.ShouldBe(Personas.Cora.Subject);
        session.SentEvents().ShouldBe(
            [
                new Published.AppointmentStatusChanged(booked.Id, booked.CaseId, Published.AppointmentStatus.Completed, Published.AppointmentStatus.Booked, completed.CompletedAt!.Value),
                new Published.AppointmentCompleted(booked.Id, booked.CaseId, Published.AppointmentType.Specialist, completed.CompletedAt!.Value, milestoneId),
            ],
            ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task MarkNoShow_PublishesAppointmentMissed_WithTheNoShowReason()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var booked = await AppointmentApi.ChangedAsync(cora, await AppointmentApi.CreateAsync(cora), "book");

        var (noShow, session) = await factory.TrackAsync(() => AppointmentApi.ChangedAsync(cora, booked, "markNoShow"));

        noShow.Status.ShouldBe(AppointmentStatus.NoShow);
        noShow.NoShowBy.ShouldBe(Personas.Cora.Subject);
        noShow.MissedReason.ShouldBe(MissedReason.NoShow);
        noShow.MissedAt.ShouldBe(noShow.NoShowAt);
        session.SentEvents().ShouldBe(
            [
                new Published.AppointmentStatusChanged(booked.Id, booked.CaseId, Published.AppointmentStatus.NoShow, Published.AppointmentStatus.Booked, noShow.NoShowAt!.Value),
                new Published.AppointmentMissed(booked.Id, booked.CaseId, Published.AppointmentType.FollowUp, booked.ScheduledAt, noShow.MissedAt!.Value, "no-show"),
            ],
            ignoreOrder: true);
    }

    [IntegrationTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_AProposedOrBookedAppointment_PublishesTheStatusChange(bool book)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var appointment = await AppointmentApi.CreateAsync(cora);
        if (book)
        {
            appointment = await AppointmentApi.ChangedAsync(cora, appointment, "book");
        }

        var (canceled, session) = await factory.TrackAsync(() => AppointmentApi.ChangedAsync(cora, appointment, "cancel"));

        canceled.Status.ShouldBe(AppointmentStatus.Canceled);
        canceled.CanceledBy.ShouldBe(Personas.Cora.Subject);
        session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.AppointmentStatusChanged(
            appointment.Id,
            appointment.CaseId,
            Published.AppointmentStatus.Canceled,
            book ? Published.AppointmentStatus.Booked : Published.AppointmentStatus.Proposed,
            canceled.CanceledAt!.Value));
    }

    [IntegrationFact]
    public async Task Book_AfterTheStartPassed_Returns409WithTheRule_AndSchedulesNothing()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var start = DateTimeOffset.UtcNow.AddSeconds(2);
        var proposed = await AppointmentApi.CreateAsync(cora, AppointmentApi.NewAppointment(Guid.CreateVersion7(), start));
        await Task.Delay(start - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(200), CancellationToken);

        using var response = await AppointmentApi.CommandAsync(cora, proposed.Id, "book", proposed.Etag);

        var problem = await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty(DomainProblems.RuleExtension).GetString().ShouldBe("appointment.start-in-the-past");
        (await AppointmentApi.GetAsync(cora, proposed.Id)).Status.ShouldBe(AppointmentStatus.Proposed);
        (await AppointmentApi.ScheduledCheckAsync(factory.Database, proposed.Id)).ShouldBeNull();
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_WithoutIfMatch_Returns428(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var appointment = await AppointmentApi.CreateAsync(cora);

        using var response = await AppointmentApi.CommandAsync(cora, appointment.Id, method, ifMatch: null);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionRequired);
        (await AppointmentApi.GetAsync(cora, appointment.Id)).Etag.ShouldBe(appointment.Etag);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_WithAStaleETag_Returns412_WithTheCurrentETag(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var proposed = await AppointmentApi.CreateAsync(cora);
        var booked = await AppointmentApi.ChangedAsync(cora, proposed, "book");

        using var response = await AppointmentApi.CommandAsync(cora, proposed.Id, method, proposed.Etag);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionFailed);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(booked.Etag);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_OnAMissingAppointment_Returns404(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await AppointmentApi.CommandAsync(cora, Guid.CreateVersion7(), method, "\"1\"");

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationTheory]
    [InlineData("complete", "completing it")]
    [InlineData("markNoShow", "marking it a no-show")]
    public async Task Command_OnAProposal_Returns409_AndChangesNothing(string method, string verb)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var appointment = await AppointmentApi.CreateAsync(cora);

        using var response = await AppointmentApi.CommandAsync(cora, appointment.Id, method, appointment.Etag);

        var problem = await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("detail").GetString().ShouldBe($"Appointment {appointment.Id} is Proposed; {verb} is not allowed in that status.");
        (await AppointmentApi.GetAsync(cora, appointment.Id)).ShouldBeEquivalentTo(appointment);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_OnACanceledAppointment_Returns409(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var canceled = await AppointmentApi.ChangedAsync(cora, await AppointmentApi.CreateAsync(cora), "cancel");

        using var response = await AppointmentApi.CommandAsync(cora, canceled.Id, method, canceled.Etag);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
    }

    [IntegrationFact]
    public async Task Get_AMissingAppointment_Returns404()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/appointments/{Guid.CreateVersion7()}", CancellationToken);

        (await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound)).GetProperty("detail").GetString().ShouldNotBeNull().ShouldContain("does not exist");
    }

    [IntegrationFact]
    public async Task Get_TheEmptyGuid_Returns400()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/appointments/{Guid.Empty}", CancellationToken);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
