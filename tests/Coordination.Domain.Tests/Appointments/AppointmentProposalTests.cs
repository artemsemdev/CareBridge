using Coordination.Domain.Appointments;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.Appointments;

/// <summary>Proposing an appointment: what it records, and the first invalid input it refuses.</summary>
public sealed class AppointmentProposalTests
{
    [Fact]
    public void Propose_RecordsTheAppointment_Proposed()
    {
        var appointment = Appointment.Propose(
                Synthetic.CaseId, AppointmentType.LabWork, Synthetic.AppointmentStart, 15, "  Synthetic Lab  ", Synthetic.MilestoneId, Synthetic.Now)
            .ShouldSucceed();

        appointment.ShouldSatisfyAllConditions(
            () => appointment.Id.ShouldNotBe(Guid.Empty),
            () => appointment.Id.Version.ShouldBe(7),
            () => appointment.CaseId.ShouldBe(Synthetic.CaseId),
            () => appointment.Type.ShouldBe(AppointmentType.LabWork),
            () => appointment.ScheduledAt.ShouldBe(Synthetic.AppointmentStart),
            () => appointment.DurationMinutes.ShouldBe(15),
            () => appointment.Location.ShouldBe("Synthetic Lab"),
            () => appointment.MilestoneId.ShouldBe(Synthetic.MilestoneId),
            () => appointment.Status.ShouldBe(AppointmentStatus.Proposed),
            () => appointment.ProposedAt.ShouldBe(Synthetic.Now),
            () => appointment.BookedAt.ShouldBeNull(),
            () => appointment.MissedAfter.ShouldBeNull(),
            () => appointment.MissedAt.ShouldBeNull(),
            () => appointment.IsClosed.ShouldBeFalse(),
            () => appointment.IsOverdue(Synthetic.AppointmentStart.AddDays(30)).ShouldBeFalse("a proposal is never overdue"),
            () => appointment.DomainEvents.ShouldBe([new AppointmentProposed(appointment.Id, Synthetic.Now)]));
    }

    [Fact]
    public void Propose_WithoutDurationOrLocationOrMilestone_UsesTheDefaults()
    {
        var appointment = Appointment.Propose(
                Synthetic.CaseId, AppointmentType.Specialist, Synthetic.AppointmentStart, null, null, null, Synthetic.Now)
            .ShouldSucceed();

        appointment.DurationMinutes.ShouldBe(Appointment.DefaultDurationMinutes);
        appointment.Location.ShouldBeEmpty();
        appointment.MilestoneId.ShouldBeNull();
    }

    [Fact]
    public void Propose_WithoutCase_IsRefused() =>
        Propose(caseId: Guid.Empty).ShouldFailOn("caseId");

    [Fact]
    public void Propose_WithAnUnknownType_IsRefused() =>
        Propose(type: (AppointmentType)42).ShouldFailOn("type");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1_440)]
    public void Propose_StartingNowOrInThePast_IsRefused(int minutes) =>
        Propose(scheduledAt: Synthetic.Now.AddMinutes(minutes)).ShouldFailOn("scheduledAt").Problem.ShouldContain("future");

    [Fact]
    public void Propose_MoreThanAYearAhead_IsRefused() =>
        Propose(scheduledAt: Synthetic.Now + Appointment.MaxScheduledAhead + TimeSpan.FromMinutes(1)).ShouldFailOn("scheduledAt");

    [Fact]
    public void Propose_ExactlyAYearAhead_IsAccepted() =>
        Propose(scheduledAt: Synthetic.Now + Appointment.MaxScheduledAhead).ShouldSucceed();

    [Theory]
    [InlineData(Appointment.MinDurationMinutes - 1)]
    [InlineData(Appointment.MaxDurationMinutes + 1)]
    [InlineData(0)]
    [InlineData(-30)]
    public void Propose_WithADurationOutOfRange_IsRefused(int minutes) =>
        Propose(durationMinutes: minutes).ShouldFailOn("durationMinutes");

    [Theory]
    [InlineData(Appointment.MinDurationMinutes)]
    [InlineData(Appointment.MaxDurationMinutes)]
    public void Propose_WithABoundaryDuration_IsAccepted(int minutes) =>
        Propose(durationMinutes: minutes).ShouldSucceed().DurationMinutes.ShouldBe(minutes);

    [Fact]
    public void Propose_WithATooLongLocation_IsRefused() =>
        Propose(location: new string('x', Appointment.MaxLocationLength + 1)).ShouldFailOn("location");

    [Fact]
    public void Propose_WithALocationThatFitsOnceTrimmed_IsAccepted() =>
        Propose(location: "  " + new string('x', Appointment.MaxLocationLength) + "  ").ShouldSucceed()
            .Location.Length.ShouldBe(Appointment.MaxLocationLength);

    [Fact]
    public void Propose_WithAnEmptyMilestone_IsRefused() =>
        Propose(milestoneId: Guid.Empty).ShouldFailOn("milestoneId");

    private static Common.Result<Appointment> Propose(
        Guid? caseId = null,
        AppointmentType type = AppointmentType.FollowUp,
        DateTimeOffset? scheduledAt = null,
        int? durationMinutes = 30,
        string? location = "Synthetic Clinic",
        Guid? milestoneId = null) =>
        Appointment.Propose(
            caseId ?? Synthetic.CaseId,
            type,
            scheduledAt ?? Synthetic.AppointmentStart,
            durationMinutes,
            location,
            milestoneId,
            Synthetic.Now);
}
