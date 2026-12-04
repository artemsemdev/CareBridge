using CareBridge.BuildingBlocks.Testing.Time;
using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.Appointments;

/// <summary>
/// The missed-appointment policy and check (<see cref="Appointment.DetectMissed"/>), driven by a fake clock: the check
/// reports a booked appointment missed once, at or after its grace period, and is idempotent and stale-safe.
/// </summary>
public sealed class MissedDetectionTests
{
    [Fact]
    public void Policy_Default_IsFourHours() =>
        MissedAppointmentPolicy.Default.GracePeriod.ShouldBe(TimeSpan.FromHours(4));

    [Theory]
    [InlineData(1, true)]
    [InlineData(4 * 60, true)]
    [InlineData(7 * 24 * 60, true)]
    [InlineData(7 * 24 * 60 + 1, false)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    public void Policy_IsValid_WhenPositiveAndAtMostAWeek(int minutes, bool valid) =>
        new MissedAppointmentPolicy(TimeSpan.FromMinutes(minutes)).IsValid.ShouldBe(valid);

    [Fact]
    public void Policy_MissedAfter_IsTheStartPlusTheGracePeriod() =>
        new MissedAppointmentPolicy(TimeSpan.FromMinutes(90)).MissedAfter(Synthetic.AppointmentStart)
            .ShouldBe(Synthetic.AppointmentStart.AddMinutes(90));

    [Fact]
    public void Check_OnAFakeClock_ReportsTheAppointmentMissedOnlyOnceTheGracePeriodPassed()
    {
        var clock = TestClock.Create();
        var appointment = Synthetic.ProposedAppointment();
        appointment.Book(Synthetic.Cora, MissedAppointmentPolicy.Default, clock.GetUtcNow()).ShouldSucceed();
        appointment.DequeueDomainEvents();
        var missedAfter = appointment.MissedAfter!.Value;

        clock.AdvanceTo(Synthetic.AppointmentStart.AddHours(1));
        appointment.DetectMissed(missedAfter, clock.GetUtcNow()).Value.ShouldBe(new MissNotDue(missedAfter));
        appointment.IsOverdue(clock.GetUtcNow()).ShouldBeFalse();

        clock.AdvanceTo(missedAfter);
        appointment.DetectMissed(missedAfter, clock.GetUtcNow()).Value.ShouldBe(new MissRecorded(missedAfter));

        appointment.ShouldSatisfyAllConditions(
            () => appointment.Status.ShouldBe(AppointmentStatus.Booked, "the check never marks a no-show"),
            () => appointment.MissedAt.ShouldBe(missedAfter),
            () => appointment.MissedReason.ShouldBe(MissedReason.NotCompleted),
            () => appointment.IsOverdue(clock.GetUtcNow()).ShouldBeTrue(),
            () => appointment.DomainEvents.ShouldBe([new AppointmentMissed(appointment.Id, MissedReason.NotCompleted, missedAfter)]));
    }

    [Fact]
    public void Check_RunAgain_AnswersAlreadyMissed_AndRaisesNothing()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;
        appointment.DetectMissed(missedAfter, missedAfter.AddMinutes(1));
        appointment.DequeueDomainEvents();

        appointment.DetectMissed(missedAfter, missedAfter.AddHours(5)).Value
            .ShouldBe(new AlreadyMissed(missedAfter.AddMinutes(1), MissedReason.NotCompleted));

        appointment.MissedAt.ShouldBe(missedAfter.AddMinutes(1));
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Check_AfterANoShow_AnswersAlreadyMissed()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.NoShow);

        appointment.DetectMissed(Synthetic.AppointmentStart.AddHours(4), Synthetic.AppointmentStart.AddHours(4)).Value
            .ShouldBe(new AlreadyMissed(Synthetic.Now, MissedReason.NoShow));
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.Canceled)]
    public void Check_OnAClosedAppointment_IsAnInvalidTransition_AndChangesNothing(AppointmentStatus status)
    {
        var appointment = Synthetic.AppointmentIn(status);
        var missedAfter = Synthetic.AppointmentStart.AddHours(4);

        appointment.DetectMissed(missedAfter, missedAfter.AddHours(1)).Value
            .ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("DetectMissed");

        appointment.MissedAt.ShouldBeNull();
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Check_OnAProposal_IsAnInvalidTransition() =>
        Synthetic.ProposedAppointment().DetectMissed(Synthetic.AppointmentStart, Synthetic.AppointmentStart.AddDays(1)).Value
            .ShouldBeOfType<DomainError.InvalidTransition>().From.ShouldBe("Proposed");

    [Fact]
    public void Check_ScheduledForAnotherInstant_IsStale_AndChangesNothing()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;

        appointment.DetectMissed(missedAfter.AddMinutes(-30), missedAfter.AddHours(1)).Value
            .ShouldBe(new StaleMissCheck(missedAfter));

        appointment.MissedAt.ShouldBeNull();
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Check_RunEarly_IsNotDue_AndChangesNothing()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;

        appointment.DetectMissed(missedAfter, missedAfter.AddTicks(-1)).Value.ShouldBe(new MissNotDue(missedAfter));

        appointment.MissedAt.ShouldBeNull();
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void ReasonCodes_AreTheContractCodes()
    {
        MissedReasonCodes.CodeOf(MissedReason.NoShow).ShouldBe("no-show");
        MissedReasonCodes.CodeOf(MissedReason.NotCompleted).ShouldBe("not-completed");
        Should.Throw<ArgumentOutOfRangeException>(() => MissedReasonCodes.CodeOf((MissedReason)42));
    }
}
