using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.Appointments;

/// <summary>
/// The appointment lifecycle: each action from each status, what it records, the events it raises, and the booking rule.
/// The full allowed/refused table is <see cref="AppointmentStateMachineTests"/> and the legacy acceptance cases.
/// </summary>
public sealed class AppointmentLifecycleTests
{
    private static readonly DateTimeOffset Later = Synthetic.Now.AddMinutes(20);

    [Fact]
    public void Book_MovesToBooked_RecordsWhoAndWhen_AndFixesMissedAfter()
    {
        var appointment = Synthetic.ProposedAppointment();
        var policy = new MissedAppointmentPolicy(TimeSpan.FromHours(2));

        var transition = appointment.Book(Synthetic.Cora, policy, Later).ShouldSucceed();

        transition.ShouldBe(new Transition<AppointmentStatus>(AppointmentStatus.Proposed, AppointmentStatus.Booked));
        appointment.ShouldSatisfyAllConditions(
            () => appointment.Status.ShouldBe(AppointmentStatus.Booked),
            () => appointment.BookedAt.ShouldBe(Later),
            () => appointment.BookedBy.ShouldBe(Synthetic.Cora),
            () => appointment.MissedAfter.ShouldBe(Synthetic.AppointmentStart.AddHours(2)),
            () => appointment.MissedAt.ShouldBeNull(),
            () => appointment.DomainEvents.ShouldBe([
                new AppointmentStatusChanged(appointment.Id, AppointmentStatus.Proposed, AppointmentStatus.Booked, Later),
            ]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(600)]
    public void Book_OnceTheStartHasPassed_IsARuleViolation_AndChangesNothing(int minutesAfterStart)
    {
        var appointment = Synthetic.ProposedAppointment();

        var error = appointment.Book(Synthetic.Cora, MissedAppointmentPolicy.Default, Synthetic.AppointmentStart.AddMinutes(minutesAfterStart))
            .ShouldFailWith<Transition<AppointmentStatus>, DomainError.RuleViolated>();

        error.Rule.ShouldBe("appointment.start-in-the-past");
        appointment.Status.ShouldBe(AppointmentStatus.Proposed);
        appointment.BookedAt.ShouldBeNull();
        appointment.MissedAfter.ShouldBeNull();
        appointment.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Book_JustBeforeTheStart_IsAccepted() =>
        Synthetic.ProposedAppointment()
            .Book(Synthetic.Cora, MissedAppointmentPolicy.Default, Synthetic.AppointmentStart.AddTicks(-1))
            .ShouldSucceed();

    [Fact]
    public void Book_WhenAlreadyBooked_IsAnInvalidTransition_BeforeTheStartRule()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);

        var error = appointment.Book(Synthetic.Cora, MissedAppointmentPolicy.Default, Synthetic.AppointmentStart.AddDays(1))
            .ShouldFailWith<Transition<AppointmentStatus>, DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("Appointment", appointment.Id, "Booked", "Book"));
    }

    [Fact]
    public void Complete_MovesToCompleted_RecordingWhoAndWhen()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);

        appointment.Complete(Synthetic.Casey, Later).ShouldSucceed()
            .ShouldBe(new Transition<AppointmentStatus>(AppointmentStatus.Booked, AppointmentStatus.Completed));

        appointment.ShouldSatisfyAllConditions(
            () => appointment.Status.ShouldBe(AppointmentStatus.Completed),
            () => appointment.CompletedAt.ShouldBe(Later),
            () => appointment.CompletedBy.ShouldBe(Synthetic.Casey),
            () => appointment.IsClosed.ShouldBeTrue(),
            () => appointment.DomainEvents.ShouldBe([
                new AppointmentStatusChanged(appointment.Id, AppointmentStatus.Booked, AppointmentStatus.Completed, Later),
            ]));
    }

    [Fact]
    public void Complete_AfterItWasReportedMissed_IsAllowed_AndKeepsTheMiss()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;
        appointment.DetectMissed(missedAfter, missedAfter).Value.ShouldBeOfType<MissRecorded>();
        appointment.DequeueDomainEvents();

        appointment.Complete(Synthetic.Cora, missedAfter.AddHours(1)).ShouldSucceed();

        appointment.Status.ShouldBe(AppointmentStatus.Completed);
        appointment.MissedReason.ShouldBe(MissedReason.NotCompleted);
        appointment.IsOverdue(missedAfter.AddHours(2)).ShouldBeFalse("a closed appointment is not overdue");
        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentStatusChanged>();
    }

    [Theory]
    [InlineData(AppointmentStatus.Proposed)]
    [InlineData(AppointmentStatus.Booked)]
    public void Cancel_FromAnOpenStatus_MovesToCanceled(AppointmentStatus from)
    {
        var appointment = Synthetic.AppointmentIn(from);

        appointment.Cancel(Synthetic.Cora, Later).ShouldSucceed();

        appointment.Status.ShouldBe(AppointmentStatus.Canceled);
        appointment.CanceledAt.ShouldBe(Later);
        appointment.CanceledBy.ShouldBe(Synthetic.Cora);
        appointment.DomainEvents.ShouldBe([new AppointmentStatusChanged(appointment.Id, from, AppointmentStatus.Canceled, Later)]);
    }

    [Fact]
    public void MarkNoShow_MovesToNoShow_AndRecordsTheMiss()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);

        appointment.MarkNoShow(Synthetic.Cora, Later).ShouldSucceed();

        appointment.ShouldSatisfyAllConditions(
            () => appointment.Status.ShouldBe(AppointmentStatus.NoShow),
            () => appointment.NoShowAt.ShouldBe(Later),
            () => appointment.NoShowBy.ShouldBe(Synthetic.Cora),
            () => appointment.MissedAt.ShouldBe(Later),
            () => appointment.MissedReason.ShouldBe(MissedReason.NoShow),
            () => appointment.DomainEvents.ShouldBe([
                new AppointmentStatusChanged(appointment.Id, AppointmentStatus.Booked, AppointmentStatus.NoShow, Later),
                new AppointmentMissed(appointment.Id, MissedReason.NoShow, Later),
            ]));
    }

    [Fact]
    public void MarkNoShow_AfterTheCheckReportedItMissed_DoesNotReportItAgain()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;
        appointment.DetectMissed(missedAfter, missedAfter);
        appointment.DequeueDomainEvents();

        appointment.MarkNoShow(Synthetic.Cora, missedAfter.AddMinutes(5)).ShouldSucceed();

        appointment.Status.ShouldBe(AppointmentStatus.NoShow);
        appointment.MissedAt.ShouldBe(missedAfter, "the first report stands");
        appointment.MissedReason.ShouldBe(MissedReason.NotCompleted);
        appointment.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AppointmentStatusChanged>();
    }

    [Theory]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.Canceled)]
    [InlineData(AppointmentStatus.NoShow)]
    public void EveryAction_FromAClosedStatus_IsAnInvalidTransition_AndChangesNothing(AppointmentStatus closed)
    {
        foreach (var action in Enum.GetValues<AppointmentAction>())
        {
            var appointment = Synthetic.AppointmentIn(closed);

            var error = appointment.Apply(action, Synthetic.Cora, MissedAppointmentPolicy.Default, Later)
                .ShouldFailWith<Transition<AppointmentStatus>, DomainError.InvalidTransition>();

            error.From.ShouldBe(closed.ToString());
            error.Action.ShouldBe(action.ToString());
            appointment.Status.ShouldBe(closed);
            appointment.DomainEvents.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(AppointmentAction.Complete)]
    [InlineData(AppointmentAction.MarkNoShow)]
    public void CompletingOrMarkingAProposal_IsAnInvalidTransition(AppointmentAction action) =>
        Synthetic.ProposedAppointment().Apply(action, Synthetic.Cora, MissedAppointmentPolicy.Default, Later)
            .ShouldFailWith<Transition<AppointmentStatus>, DomainError.InvalidTransition>();

    [Fact]
    public void Apply_AnUndefinedAction_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() =>
            Synthetic.ProposedAppointment().Apply((AppointmentAction)42, Synthetic.Cora, MissedAppointmentPolicy.Default, Later));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void EveryAction_WithoutAnActor_Throws(string actor)
    {
        foreach (var action in Enum.GetValues<AppointmentAction>())
        {
            Should.Throw<ArgumentException>(() =>
                Synthetic.AppointmentIn(AppointmentStatus.Booked).Apply(action, actor, MissedAppointmentPolicy.Default, Later));
        }
    }

    [Fact]
    public void IsOverdue_FromMissedAfter_WhileBooked()
    {
        var appointment = Synthetic.AppointmentIn(AppointmentStatus.Booked);
        var missedAfter = appointment.MissedAfter!.Value;

        appointment.IsOverdue(missedAfter.AddTicks(-1)).ShouldBeFalse();
        appointment.IsOverdue(missedAfter).ShouldBeTrue();
        appointment.IsOverdue(missedAfter.AddDays(3)).ShouldBeTrue();
    }
}

/// <summary>The appointment state machine as a table: every status against every action.</summary>
public sealed class AppointmentStateMachineTests
{
    public static TheoryData<AppointmentStatus, AppointmentAction, AppointmentStatus?> Table => new()
    {
        { AppointmentStatus.Proposed, AppointmentAction.Book, AppointmentStatus.Booked },
        { AppointmentStatus.Proposed, AppointmentAction.Complete, null },
        { AppointmentStatus.Proposed, AppointmentAction.Cancel, AppointmentStatus.Canceled },
        { AppointmentStatus.Proposed, AppointmentAction.MarkNoShow, null },
        { AppointmentStatus.Booked, AppointmentAction.Book, null },
        { AppointmentStatus.Booked, AppointmentAction.Complete, AppointmentStatus.Completed },
        { AppointmentStatus.Booked, AppointmentAction.Cancel, AppointmentStatus.Canceled },
        { AppointmentStatus.Booked, AppointmentAction.MarkNoShow, AppointmentStatus.NoShow },
        { AppointmentStatus.Completed, AppointmentAction.Book, null },
        { AppointmentStatus.Completed, AppointmentAction.Complete, null },
        { AppointmentStatus.Completed, AppointmentAction.Cancel, null },
        { AppointmentStatus.Completed, AppointmentAction.MarkNoShow, null },
        { AppointmentStatus.Canceled, AppointmentAction.Book, null },
        { AppointmentStatus.Canceled, AppointmentAction.Complete, null },
        { AppointmentStatus.Canceled, AppointmentAction.Cancel, null },
        { AppointmentStatus.Canceled, AppointmentAction.MarkNoShow, null },
        { AppointmentStatus.NoShow, AppointmentAction.Book, null },
        { AppointmentStatus.NoShow, AppointmentAction.Complete, null },
        { AppointmentStatus.NoShow, AppointmentAction.Cancel, null },
        { AppointmentStatus.NoShow, AppointmentAction.MarkNoShow, null },
    };

    [Fact]
    public void Table_CoversEveryStatusAndAction() =>
        Table.Count.ShouldBe(Enum.GetValues<AppointmentStatus>().Length * Enum.GetValues<AppointmentAction>().Length);

    [Theory]
    [MemberData(nameof(Table))]
    public void TargetStatus_FollowsTheTable(AppointmentStatus from, AppointmentAction action, AppointmentStatus? expected) =>
        Appointment.TargetStatus(from, action).ShouldBe(expected);

    [Theory]
    [MemberData(nameof(Table))]
    public void Apply_FollowsTheTable(AppointmentStatus from, AppointmentAction action, AppointmentStatus? expected)
    {
        var appointment = Synthetic.AppointmentIn(from);

        var result = appointment.Apply(action, Synthetic.Cora, MissedAppointmentPolicy.Default, Synthetic.Now.AddMinutes(1));

        result.IsSuccess.ShouldBe(expected is not null);
        appointment.Status.ShouldBe(expected ?? from);
    }
}
