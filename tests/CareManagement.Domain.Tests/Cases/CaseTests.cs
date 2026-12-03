using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.Cases;

public sealed class CaseTests
{
    /// <summary>The case state machine, written out independently of <see cref="Case.TargetStatus"/>.</summary>
    public static readonly (CaseStatus From, CaseAction Action, CaseStatus To)[] AllowedTransitions =
    [
        (CaseStatus.Open, CaseAction.Activate, CaseStatus.Active),
        (CaseStatus.Open, CaseAction.Close, CaseStatus.Closed),
        (CaseStatus.Active, CaseAction.PutOnHold, CaseStatus.OnHold),
        (CaseStatus.Active, CaseAction.Close, CaseStatus.Closed),
        (CaseStatus.Active, CaseAction.MarkReadmitted, CaseStatus.Readmitted),
        (CaseStatus.OnHold, CaseAction.Resume, CaseStatus.Active),
        (CaseStatus.OnHold, CaseAction.Close, CaseStatus.Closed),
        (CaseStatus.OnHold, CaseAction.MarkReadmitted, CaseStatus.Readmitted),
    ];

    public static TheoryData<CaseStatus, CaseAction, CaseStatus> Allowed =>
        [.. AllowedTransitions.Select(transition => (transition.From, transition.Action, transition.To))];

    public static TheoryData<CaseStatus, CaseAction> Forbidden =>
    [
        .. from status in Enum.GetValues<CaseStatus>()
           from action in Enum.GetValues<CaseAction>()
           where !AllowedTransitions.Any(transition => transition.From == status && transition.Action == action)
           select (status, action),
    ];

    [Fact]
    public void TransitionMatrix_CoversEveryStatusAndAction()
    {
        (Allowed.Count + Forbidden.Count).ShouldBe(Enum.GetValues<CaseStatus>().Length * Enum.GetValues<CaseAction>().Length);
    }

    [Fact]
    public void Open_WithValidValues_OpensCaseAndRaisesCaseOpened()
    {
        var @case = Case.Open(Patient, HeartFailure, Discharge, Now);

        @case.ShouldSatisfyAllConditions(
            () => @case.Id.ShouldNotBe(Guid.Empty),
            () => @case.Status.ShouldBe(CaseStatus.Open),
            () => @case.PatientRef.ShouldBe(Patient),
            () => @case.PrimaryDiagnosis.ShouldBe(HeartFailure),
            () => @case.DischargeDate.ShouldBe(Discharge),
            () => @case.OpenedAt.ShouldBe(Now),
            () => @case.StatusChangedAt.ShouldBe(Now),
            () => @case.EndedAt.ShouldBeNull(),
            () => @case.IsTerminal.ShouldBeFalse(),
            () => @case.DomainEvents.ShouldBe([new CaseOpened(@case.Id, Patient, DischargedOn, Now)]));
    }

    [Fact]
    public void Open_WithAGivenId_OpensTheCaseWithThatId()
    {
        // The demo seeder's fixed ids (docs/developer/demo-data.md).
        var id = Guid.Parse("0190d000-0000-7000-8000-000000900001");

        var @case = Case.Open(id, Patient, HeartFailure, Discharge, Now);

        @case.ShouldSatisfyAllConditions(
            () => @case.Id.ShouldBe(id),
            () => @case.Status.ShouldBe(CaseStatus.Open),
            () => @case.DomainEvents.ShouldBe([new CaseOpened(id, Patient, DischargedOn, Now)]));
    }

    [Fact]
    public void Open_WithAnEmptyId_Throws()
    {
        Should.Throw<ArgumentException>(() => Case.Open(Guid.Empty, Patient, HeartFailure, Discharge, Now));
    }

    [Fact]
    public void Open_WithoutAnId_GeneratesAVersion7IdFromNow()
    {
        var @case = Case.Open(Patient, HeartFailure, Discharge, Now);

        @case.Id.Version.ShouldBe(7);
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Transition_Allowed_ChangesStatusAndRaisesOneEvent(CaseStatus from, CaseAction action, CaseStatus to)
    {
        var @case = CaseIn(from);
        var later = Now.AddHours(1);

        var transition = Execute(@case, action, later).ShouldSucceed();

        @case.ShouldSatisfyAllConditions(
            () => transition.ShouldBe(new Transition<CaseStatus>(from, to)),
            () => @case.Status.ShouldBe(to),
            () => @case.StatusChangedAt.ShouldBe(later),
            () => @case.DomainEvents.ShouldBe([new CaseStatusChanged(@case.Id, from, to, @case.Outcome, later)]));
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void Transition_Forbidden_ReturnsInvalidTransitionAndChangesNothing(CaseStatus from, CaseAction action)
    {
        var @case = CaseIn(from);
        var statusChangedAt = @case.StatusChangedAt;

        var error = Execute(@case, action, Now.AddHours(1)).ShouldFailWith<DomainError.InvalidTransition>();

        @case.ShouldSatisfyAllConditions(
            () => error.ShouldBe(new DomainError.InvalidTransition("Case", @case.Id, from.ToString(), action.ToString())),
            () => @case.Status.ShouldBe(from),
            () => @case.StatusChangedAt.ShouldBe(statusChangedAt),
            () => @case.DomainEvents.ShouldBeEmpty());
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void TargetStatus_Allowed_ReturnsTheTarget(CaseStatus from, CaseAction action, CaseStatus to)
    {
        Case.TargetStatus(from, action).ShouldBe(to);
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void TargetStatus_Forbidden_ReturnsNull(CaseStatus from, CaseAction action)
    {
        Case.TargetStatus(from, action).ShouldBeNull();
    }

    [Fact]
    public void PutOnHold_RecordsTheReason_AndResumeClearsIt()
    {
        var @case = CaseIn(CaseStatus.Active);
        var reason = AReason("Patient is travelling for two weeks.");

        @case.PutOnHold(reason, Now).ShouldSucceed();
        var heldFor = @case.HoldReason;
        @case.Resume(Now).ShouldSucceed();

        heldFor.ShouldBe(reason);
        @case.HoldReason.ShouldBeNull();
    }

    [Theory]
    [InlineData(CaseStatus.Open)]
    [InlineData(CaseStatus.Active)]
    [InlineData(CaseStatus.OnHold)]
    public void Close_RecordsOutcomeAndEndTime(CaseStatus from)
    {
        var @case = CaseIn(from);
        var later = Now.AddDays(20);

        @case.Close(CaseOutcome.LostToFollowUp, later).ShouldSucceed();

        @case.ShouldSatisfyAllConditions(
            () => @case.Outcome.ShouldBe(CaseOutcome.LostToFollowUp),
            () => @case.EndedAt.ShouldBe(later),
            () => @case.HoldReason.ShouldBeNull(),
            () => @case.IsTerminal.ShouldBeTrue(),
            () => @case.DomainEvents.ShouldBe([new CaseStatusChanged(@case.Id, from, CaseStatus.Closed, CaseOutcome.LostToFollowUp, later)]));
    }

    [Fact]
    public void Close_WithUndefinedOutcome_ReturnsValidationFailedAndChangesNothing()
    {
        var @case = CaseIn(CaseStatus.Active);

        var error = @case.Close((CaseOutcome)42, Now).ShouldFailWith<DomainError.ValidationFailed>();

        error.Field.ShouldBe("outcome");
        @case.Status.ShouldBe(CaseStatus.Active);
        @case.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void MarkReadmitted_EndsTheCaseWithoutOutcome()
    {
        var @case = CaseIn(CaseStatus.OnHold);

        @case.MarkReadmitted(Now).ShouldSucceed();

        @case.ShouldSatisfyAllConditions(
            () => @case.Status.ShouldBe(CaseStatus.Readmitted),
            () => @case.Outcome.ShouldBeNull(),
            () => @case.HoldReason.ShouldBeNull(),
            () => @case.EndedAt.ShouldBe(Now),
            () => @case.IsTerminal.ShouldBeTrue());
    }

    [Fact]
    public void DequeueDomainEvents_ReturnsTheEventsOnceAndClearsThem()
    {
        var @case = OpenCase();
        @case.Activate(Now).ShouldSucceed();

        var events = @case.DequeueDomainEvents();

        events.Count.ShouldBe(2);
        events[0].ShouldBeOfType<CaseOpened>();
        events[1].ShouldBeOfType<CaseStatusChanged>();
        @case.DomainEvents.ShouldBeEmpty();
        @case.DequeueDomainEvents().ShouldBeEmpty();
    }

    /// <summary>Runs one case action with synthetic arguments.</summary>
    internal static Result<Transition<CaseStatus>> Execute(Case @case, CaseAction action, DateTimeOffset now) => action switch
    {
        CaseAction.Activate => @case.Activate(now),
        CaseAction.PutOnHold => @case.PutOnHold(AReason(), now),
        CaseAction.Resume => @case.Resume(now),
        CaseAction.Close => @case.Close(CaseOutcome.GoalsMet, now),
        CaseAction.MarkReadmitted => @case.MarkReadmitted(now),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}
