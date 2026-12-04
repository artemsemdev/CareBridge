using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.DetectMissedAppointments;
using Coordination.Api.Features.Shared;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.Appointments;
using Microsoft.Extensions.DependencyInjection;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// The missed-appointment check against the real database and outbox, run at chosen instants instead of waiting for the
/// scheduled message (Coordination.Integration.Tests waits for it): reported once at or after <c>missedAfter</c>, through
/// the outbox; idempotent; and a no-op early (rescheduled), for a stale schedule, a closed appointment or an unknown one.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class MissedAppointmentDetectionTests(CoordinationApiFactory factory)
{
    [IntegrationFact]
    public async Task Check_AtMissedAfter_ReportsTheAppointmentMissedOnce_AndKeepsItBooked()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var milestoneId = Guid.CreateVersion7();
        var booked = await AppointmentApi.ChangedAsync(
            cora, await AppointmentApi.CreateAsync(cora, AppointmentApi.NewAppointment(Guid.CreateVersion7(), milestoneId: milestoneId)), "book");
        var missedAfter = booked.MissedAfter.ShouldNotBeNull();

        (await DetectAsync(booked.Id, missedAfter, missedAfter.AddTicks(-10))).ShouldBe(MissCheckOutcome.NotDue(missedAfter));
        var (outcome, session) = await factory.TrackAsync(() => DetectAsync(booked.Id, missedAfter, missedAfter));
        var (again, replay) = await factory.TrackAsync(() => DetectAsync(booked.Id, missedAfter, missedAfter.AddMinutes(5)));

        outcome.ShouldBe(MissCheckOutcome.Missed);
        session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.AppointmentMissed(
            booked.Id, booked.CaseId, Published.AppointmentType.FollowUp, booked.ScheduledAt, missedAfter, "not-completed", milestoneId));
        again.ShouldBe(MissCheckOutcome.Unchanged);
        replay.SentEvents().ShouldBeEmpty();

        var missed = await AppointmentApi.GetAsync(cora, booked.Id);
        missed.Status.ShouldBe(AppointmentStatus.Booked);
        missed.MissedAt.ShouldBe(missedAfter);
        missed.MissedReason.ShouldBe(MissedReason.NotCompleted);
        missed.Etag.ShouldNotBe(booked.Etag);

        // A late completion still completes the appointment, and its milestone, without a second miss.
        var (completed, completion) = await factory.TrackAsync(() => AppointmentApi.ChangedAsync(cora, missed, "complete"));
        completed.Status.ShouldBe(AppointmentStatus.Completed);
        completion.SentEvents<Published.AppointmentCompleted>().ShouldHaveSingleItem().MilestoneId.ShouldBe(milestoneId);
        completion.SentEvents<Published.AppointmentMissed>().ShouldBeEmpty();
    }

    [IntegrationTheory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("markNoShow")]
    public async Task Check_AfterTheAppointmentWasClosed_ChangesAndPublishesNothing(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var booked = await AppointmentApi.ChangedAsync(cora, await AppointmentApi.CreateAsync(cora), "book");
        var closed = await AppointmentApi.ChangedAsync(cora, booked, method);
        var missedAfter = booked.MissedAfter.ShouldNotBeNull();

        var (outcome, session) = await factory.TrackAsync(() => DetectAsync(booked.Id, missedAfter, missedAfter.AddHours(1)));

        outcome.ShouldBe(MissCheckOutcome.Unchanged);
        session.SentEvents().ShouldBeEmpty();
        (await AppointmentApi.GetAsync(cora, booked.Id)).ShouldBeEquivalentTo(closed);
    }

    [IntegrationFact]
    public async Task Check_ScheduledForAnotherInstant_IsStale_AndChangesNothing()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var booked = await AppointmentApi.ChangedAsync(cora, await AppointmentApi.CreateAsync(cora), "book");
        var missedAfter = booked.MissedAfter.ShouldNotBeNull();

        var (outcome, session) = await factory.TrackAsync(() => DetectAsync(booked.Id, missedAfter.AddHours(-1), missedAfter.AddHours(1)));

        outcome.ShouldBe(MissCheckOutcome.Unchanged);
        session.SentEvents().ShouldBeEmpty();
        (await AppointmentApi.GetAsync(cora, booked.Id)).ShouldBeEquivalentTo(booked);
    }

    [IntegrationFact]
    public async Task Check_OfAnUnknownAppointment_IsDropped() =>
        (await DetectAsync(Guid.CreateVersion7(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)).ShouldBe(MissCheckOutcome.Unchanged);

    [IntegrationFact]
    public async Task Booking_SchedulesOneCheckAtMissedAfter_AndCancelingLeavesItToBeDropped()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var booked = await AppointmentApi.ChangedAsync(cora, await AppointmentApi.CreateAsync(cora), "book");

        await AppointmentApi.ChangedAsync(cora, booked, "cancel");

        // The check stays scheduled: when it fires it finds the appointment canceled and does nothing (see above).
        (await AppointmentApi.ScheduledCheckAsync(factory.Database, booked.Id)).ShouldBe(booked.MissedAfter);
        (await TaskApi.ScalarAsync(
            factory.Database,
            "select count(*) from wolverine.wolverine_incoming_envelopes where position(convert_to(@id::text, 'UTF8') in body) > 0",
            booked.Id)).ShouldBe(1L);
    }

    private async Task<MissCheckOutcome> DetectAsync(Guid appointmentId, DateTimeOffset missedAfter, DateTimeOffset now)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MissedAppointmentDetector>()
            .DetectAsync(appointmentId, missedAfter, now, TestContext.Current.CancellationToken);
    }
}
