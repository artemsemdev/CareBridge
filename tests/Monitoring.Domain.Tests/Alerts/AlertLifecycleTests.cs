using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;
using AlertAcknowledgedEvent = Monitoring.Domain.Alerts.AlertAcknowledged;
using AlertEscalatedEvent = Monitoring.Domain.Alerts.AlertEscalated;
using AlertRaisedEvent = Monitoring.Domain.Alerts.AlertRaised;
using AlertResolvedEvent = Monitoring.Domain.Alerts.AlertResolved;

namespace Monitoring.Domain.Tests.Alerts;

/// <summary>
/// The alert's lifecycle: how it is raised from a rule hit or a missed milestone, the transitions Open → Acknowledged →
/// Resolved (and Open → Resolved), the refused ones, escalation as a recorded fact, and repeats.
/// </summary>
public sealed class AlertLifecycleTests
{
    private const string Cora = "synthetic-persona-cora";

    private const string DrLee = "synthetic-persona-dr-lee";

    private static readonly TimeSpan Sla = TimeSpan.FromMinutes(15);

    private static readonly ResolutionNote Note = ResolutionNote.Create("Called the patient; the probe was loose.").ShouldSucceed();

    /// <summary>Every status and action, with the status the state machine leads to (null: refused).</summary>
    public static TheoryData<AlertStatus, AlertAction, AlertStatus?> StateMachine => new()
    {
        { AlertStatus.Open, AlertAction.Acknowledge, AlertStatus.Acknowledged },
        { AlertStatus.Open, AlertAction.Resolve, AlertStatus.Resolved },
        { AlertStatus.Open, AlertAction.Escalate, AlertStatus.Open },
        { AlertStatus.Acknowledged, AlertAction.Acknowledge, null },
        { AlertStatus.Acknowledged, AlertAction.Resolve, AlertStatus.Resolved },
        { AlertStatus.Acknowledged, AlertAction.Escalate, null },
        { AlertStatus.Resolved, AlertAction.Acknowledge, null },
        { AlertStatus.Resolved, AlertAction.Resolve, null },
        { AlertStatus.Resolved, AlertAction.Escalate, null },
    };

    [Theory]
    [MemberData(nameof(StateMachine))]
    public void TargetStatus_IsTheStateMachine(AlertStatus from, AlertAction action, AlertStatus? to) =>
        Alert.TargetStatus(from, action).ShouldBe(to);

    [Fact]
    public void Raise_FromAThresholdHit_CopiesTheHitAndIsOpen()
    {
        var hit = Hits.CriticalOxygen();

        var alert = Alert.Raise(hit);

        alert.Id.ShouldNotBe(Guid.Empty);
        alert.CaseId.ShouldBe(hit.CaseId);
        alert.Type.ShouldBe(AlertType.Threshold);
        alert.Severity.ShouldBe(Severity.Critical);
        alert.Status.ShouldBe(AlertStatus.Open);
        alert.Title.ShouldBe(hit.Title);
        alert.Description.ShouldBe(hit.Description);
        alert.RuleId.ShouldBe(hit.Rule.Id);
        alert.RuleVersion.ShouldBe(hit.Rule.Version);
        alert.ObservationCode.ShouldBe(hit.ObservationType.Code);
        alert.ObservationId.ShouldBe(hit.ObservationId);
        alert.ObservationIds.ShouldBe([hit.ObservationId]);
        alert.MilestoneId.ShouldBeNull();
        alert.RaisedAt.ShouldBe(hit.EvaluatedAt);
        alert.EffectiveAt.ShouldBe(hit.Evidence.Readings.Single().EffectiveAt);
        alert.LastOccurredAt.ShouldBe(hit.EvaluatedAt);
        alert.RepeatCount.ShouldBe(0);
        alert.DeduplicationKey.ShouldBe(hit.Rule.Id);
        alert.Evidence.ShouldNotBeNull().Limit.ShouldBe(hit.Evidence.Limit);
        alert.Evidence.Readings.Single().ObservationId.ShouldBe(hit.ObservationId);
        alert.Evidence.Change.ShouldBeNull();
        alert.Evidence.WindowStart.ShouldBeNull();
        alert.DomainEvents.ShouldBe([new AlertRaisedEvent(alert.Id, hit.EvaluatedAt)]);
    }

    [Fact]
    public void Raise_FromATrendHit_IsATrendAlertWithTheWindow()
    {
        var hit = Hits.WeightTrend()[0];

        var alert = Alert.Raise(hit);

        alert.Type.ShouldBe(AlertType.Trend);
        var evidence = alert.Evidence.ShouldNotBeNull();
        evidence.Change.ShouldBe(hit.Evidence.Change);
        evidence.WindowStart.ShouldBe(hit.Evidence.Window!.Start);
        evidence.WindowEnd.ShouldBe(hit.Evidence.Window.End);
        evidence.Readings.Count.ShouldBe(hit.Evidence.Readings.Count);
        alert.EffectiveAt.ShouldBe(hit.Evidence.Window.End, "a trend alert's reading is the window's anchor, its latest reading");
        alert.EffectiveAt.ShouldBe(hit.Evidence.Readings.Single(reading => reading.ObservationId == hit.ObservationId).EffectiveAt);
    }

    [Fact]
    public void Raise_FromABackDatedReading_RaisesNowAndKeepsTheReadingsTime()
    {
        // A reading taken ten days ago that only arrives now, like the demo generator's history or a late device batch.
        var takenAt = Synthetic.Now.AddDays(-10);
        var reading = Readings.Of(ObservationType.OxygenSaturation, 86m, takenAt);
        var hit = Hits.OxygenRule.Evaluate(reading, Synthetic.Now).ShouldNotBeNull();

        var alert = Alert.Raise(hit);

        alert.EffectiveAt.ShouldBe(takenAt);
        alert.RaisedAt.ShouldBe(Synthetic.Now, "the lifecycle runs on monitoring's clock");
        alert.LastOccurredAt.ShouldBe(Synthetic.Now);
        alert.DomainEvents.ShouldBe([new AlertRaisedEvent(alert.Id, Synthetic.Now)]);
    }

    [Fact]
    public void Escalation_OfABackDatedReading_CountsFromTheRaiseNotTheReading()
    {
        var reading = Readings.Of(ObservationType.OxygenSaturation, 86m, Synthetic.Now.AddDays(-10));
        var alert = Alert.Raise(Hits.OxygenRule.Evaluate(reading, Synthetic.Now).ShouldNotBeNull());
        alert.DequeueDomainEvents();

        alert.EscalationDueAt(Sla).ShouldBe(Synthetic.Now + Sla);
        alert.Escalate(Sla, Synthetic.Now.AddMinutes(1)).Value.ShouldBe(new EscalationNotDue(Synthetic.Now + Sla));
        alert.EscalatedAt.ShouldBeNull("nobody could acknowledge the alert before it was raised");
    }

    [Fact]
    public void RecordRepeat_KeepsTheRaisingReadingsTime()
    {
        var alert = Hits.HighAlert();
        var raisedFrom = alert.EffectiveAt;
        var later = Hits.HighOxygen(Synthetic.Now.AddHours(2));

        alert.RecordRepeat(later).ShouldSucceed();

        alert.EffectiveAt.ShouldBe(raisedFrom);
        alert.EffectiveAt.ShouldNotBe(later.Evidence.Readings.Single().EffectiveAt);
    }

    [Fact]
    public void RaiseForMissedMilestone_RaisesAnOpenAlertWithoutDeduplicationKey()
    {
        var milestoneId = Guid.CreateVersion7();

        var alert = Alert.RaiseForMissedMilestone(Synthetic.CaseId, milestoneId, Severity.High, "  Missed: follow-up call  ", " Due yesterday. ", Synthetic.Now)
            .ShouldSucceed();

        alert.Type.ShouldBe(AlertType.MissedMilestone);
        alert.MilestoneId.ShouldBe(milestoneId);
        alert.Title.ShouldBe("Missed: follow-up call");
        alert.Description.ShouldBe("Due yesterday.");
        alert.RuleId.ShouldBeNull();
        alert.Evidence.ShouldBeNull();
        alert.ObservationIds.ShouldBeEmpty();
        alert.DeduplicationKey.ShouldBeNull();
        alert.RaisedAt.ShouldBe(Synthetic.Now);
        alert.EffectiveAt.ShouldBeNull("a missed milestone has no reading");
        alert.DomainEvents.ShouldBe([new AlertRaisedEvent(alert.Id, Synthetic.Now)]);
    }

    public static TheoryData<string, Guid, Guid, Severity, string?, string?> InvalidMilestoneAlerts => new()
    {
        { "caseId", Guid.Empty, Guid.CreateVersion7(), Severity.High, "Missed", string.Empty },
        { "milestoneId", Synthetic.CaseId, Guid.Empty, Severity.High, "Missed", string.Empty },
        { "severity", Synthetic.CaseId, Guid.CreateVersion7(), (Severity)42, "Missed", string.Empty },
        { "title", Synthetic.CaseId, Guid.CreateVersion7(), Severity.High, "   ", string.Empty },
        { "title", Synthetic.CaseId, Guid.CreateVersion7(), Severity.High, null, string.Empty },
        { "title", Synthetic.CaseId, Guid.CreateVersion7(), Severity.High, new string('t', Alert.MaxTitleLength + 1), string.Empty },
        { "description", Synthetic.CaseId, Guid.CreateVersion7(), Severity.High, "Missed", new string('d', Alert.MaxDescriptionLength + 1) },
    };

    [Theory]
    [MemberData(nameof(InvalidMilestoneAlerts))]
    public void RaiseForMissedMilestone_Invalid_FailsOnTheField(string field, Guid caseId, Guid milestoneId, Severity severity, string? title, string? description) =>
        Alert.RaiseForMissedMilestone(caseId, milestoneId, severity, title!, description!, Synthetic.Now).ShouldFailOn(field);

    [Fact]
    public void RaiseForMissedMilestone_WithoutDescription_HasAnEmptyOne() =>
        Alert.RaiseForMissedMilestone(Synthetic.CaseId, Guid.CreateVersion7(), Severity.Low, "Missed", null!, Synthetic.Now)
            .ShouldSucceed().Description.ShouldBe(string.Empty);

    [Fact]
    public void Acknowledge_Open_RecordsWhoAndWhen()
    {
        var alert = Hits.HighAlert();
        var at = Synthetic.Now.AddMinutes(3);

        var transition = alert.Acknowledge(Cora, at).ShouldSucceed();

        transition.ShouldBe(new Transition<AlertStatus>(AlertStatus.Open, AlertStatus.Acknowledged));
        alert.Status.ShouldBe(AlertStatus.Acknowledged);
        alert.AcknowledgedAt.ShouldBe(at);
        alert.AcknowledgedBy.ShouldBe(Cora);
        alert.DeduplicationKey.ShouldNotBeNull("an acknowledged alert still absorbs repeats");
        alert.DomainEvents.ShouldBe([new AlertAcknowledgedEvent(alert.Id, at)]);
    }

    [Fact]
    public void Acknowledge_Acknowledged_IsAnInvalidTransition_AndChangesNothing()
    {
        var alert = Hits.HighAlert();
        alert.Acknowledge(Cora, Synthetic.Now).ShouldSucceed();
        alert.DequeueDomainEvents();

        var error = alert.Acknowledge(DrLee, Synthetic.Now.AddMinutes(1)).Value.ShouldBeOfType<DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("Alert", alert.Id, "Acknowledged", "Acknowledge"));
        alert.AcknowledgedBy.ShouldBe(Cora);
        alert.AcknowledgedAt.ShouldBe(Synthetic.Now);
        alert.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Resolve_Open_DismissesWithoutAnAcknowledgement()
    {
        var alert = Hits.HighAlert();
        var at = Synthetic.Now.AddMinutes(5);

        var transition = alert.Resolve(Note, DrLee, at).ShouldSucceed();

        transition.ShouldBe(new Transition<AlertStatus>(AlertStatus.Open, AlertStatus.Resolved));
        alert.Status.ShouldBe(AlertStatus.Resolved);
        alert.IsResolved.ShouldBeTrue();
        alert.ResolvedAt.ShouldBe(at);
        alert.ResolvedBy.ShouldBe(DrLee);
        alert.ResolutionNote.ShouldBe(Note.Value);
        alert.AcknowledgedAt.ShouldBeNull("resolving directly must not fake an acknowledgement");
        alert.DeduplicationKey.ShouldBeNull("a resolved alert absorbs no more repeats");
        alert.DomainEvents.ShouldBe([new AlertResolvedEvent(alert.Id, at)]);
    }

    [Fact]
    public void Resolve_Acknowledged_KeepsTheAcknowledgement()
    {
        var alert = Hits.HighAlert();
        alert.Acknowledge(Cora, Synthetic.Now).ShouldSucceed();

        alert.Resolve(Note, DrLee, Synthetic.Now.AddMinutes(9)).ShouldSucceed()
            .ShouldBe(new Transition<AlertStatus>(AlertStatus.Acknowledged, AlertStatus.Resolved));

        alert.AcknowledgedBy.ShouldBe(Cora);
        alert.ResolvedBy.ShouldBe(DrLee);
    }

    [Fact]
    public void Resolved_RefusesEveryAction()
    {
        var alert = Hits.CriticalAlert();
        alert.Resolve(Note, DrLee, Synthetic.Now).ShouldSucceed();
        alert.DequeueDomainEvents();

        alert.Acknowledge(Cora, Synthetic.Now).Value.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("Acknowledge");
        alert.Resolve(Note, Cora, Synthetic.Now).Value.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("Resolve");
        alert.Escalate(Sla, Synthetic.Now.AddHours(1)).Value.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("Escalate");
        alert.RecordRepeat(Hits.CriticalOxygen()).Value.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("Repeat");

        alert.ResolvedBy.ShouldBe(DrLee);
        alert.EscalatedAt.ShouldBeNull();
        alert.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Acknowledge_WithoutAnActor_Throws() =>
        Should.Throw<ArgumentException>(() => Hits.HighAlert().Acknowledge(" ", Synthetic.Now));

    [Fact]
    public void EscalationDueAt_IsRaisedAtPlusTheSla_ForCriticalOnly()
    {
        Hits.CriticalAlert().EscalationDueAt(Sla).ShouldBe(Synthetic.Now + Sla);
        Hits.HighAlert().EscalationDueAt(Sla).ShouldBeNull();
    }

    [Fact]
    public void Escalate_BeforeTheSla_IsNotDue_AndChangesNothing()
    {
        var alert = Hits.CriticalAlert();

        alert.Escalate(Sla, Synthetic.Now + Sla - TimeSpan.FromTicks(10)).Value.ShouldBe(new EscalationNotDue(Synthetic.Now + Sla));

        alert.EscalatedAt.ShouldBeNull();
        alert.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Escalate_OpenCriticalAtTheSla_RecordsTheFactAndStaysOpen()
    {
        var alert = Hits.CriticalAlert();
        var at = Synthetic.Now + Sla;

        alert.Escalate(Sla, at).Value.ShouldBe(new EscalationRecorded(at));

        alert.EscalatedAt.ShouldBe(at);
        alert.Status.ShouldBe(AlertStatus.Open);
        alert.DomainEvents.ShouldBe([new AlertEscalatedEvent(alert.Id, at)]);
    }

    [Fact]
    public void Escalate_Twice_IsIdempotent()
    {
        var alert = Hits.CriticalAlert();
        var at = Synthetic.Now + Sla;
        alert.Escalate(Sla, at);
        alert.DequeueDomainEvents();

        alert.Escalate(Sla, at.AddMinutes(5)).Value.ShouldBe(new AlreadyEscalated(at));

        alert.EscalatedAt.ShouldBe(at);
        alert.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Escalated_CanStillBeAcknowledgedAndResolved()
    {
        var alert = Hits.CriticalAlert();
        alert.Escalate(Sla, Synthetic.Now + Sla);

        alert.Acknowledge(Cora, Synthetic.Now.AddMinutes(20)).ShouldSucceed();
        alert.Resolve(Note, Cora, Synthetic.Now.AddMinutes(30)).ShouldSucceed();

        alert.EscalatedAt.ShouldBe(Synthetic.Now + Sla);
    }

    [Fact]
    public void Escalate_Acknowledged_IsAnInvalidTransition()
    {
        var alert = Hits.CriticalAlert();
        alert.Acknowledge(Cora, Synthetic.Now.AddMinutes(1)).ShouldSucceed();

        alert.Escalate(Sla, Synthetic.Now + Sla).Value.ShouldBeOfType<DomainError.InvalidTransition>().From.ShouldBe("Acknowledged");

        alert.EscalatedAt.ShouldBeNull();
    }

    [Fact]
    public void Escalate_NotCritical_BreaksTheRule()
    {
        var alert = Hits.HighAlert();

        alert.Escalate(Sla, Synthetic.Now.AddDays(1)).Value.ShouldBeOfType<DomainError.RuleViolated>()
            .Rule.ShouldBe("alert.escalation-needs-critical");

        alert.EscalatedAt.ShouldBeNull();
    }

    [Fact]
    public void RecordRepeat_ANewObservation_CountsIt()
    {
        var alert = Hits.HighAlert();
        var later = Hits.HighOxygen(Synthetic.Now.AddHours(2));

        alert.RecordRepeat(later).ShouldSucceed().ShouldBe(1);

        alert.RepeatCount.ShouldBe(1);
        alert.ObservationIds.ShouldBe([alert.ObservationId!.Value, later.ObservationId]);
        alert.LastOccurredAt.ShouldBe(later.EvaluatedAt);
        alert.HasSeen(later.ObservationId).ShouldBeTrue();
        alert.Severity.ShouldBe(Severity.High);
        alert.DomainEvents.ShouldBeEmpty("a repeat is not a lifecycle change");
    }

    [Fact]
    public void RecordRepeat_AnEarlierHit_KeepsTheLastOccurrence()
    {
        var alert = Hits.HighAlert(Synthetic.Now);
        alert.RecordRepeat(Hits.HighOxygen(Synthetic.Now.AddHours(2))).ShouldSucceed();

        alert.RecordRepeat(Hits.HighOxygen(Synthetic.Now.AddHours(1))).ShouldSucceed().ShouldBe(2);

        alert.LastOccurredAt.ShouldBe(Synthetic.Now.AddHours(2));
    }

    [Fact]
    public void RecordRepeat_TheSameObservation_ChangesNothing()
    {
        var hit = Hits.HighOxygen();
        var alert = Alert.Raise(hit);

        alert.RecordRepeat(hit).ShouldSucceed().ShouldBe(0);

        alert.ObservationIds.Count.ShouldBe(1);
    }

    [Fact]
    public void RecordRepeat_OfAnotherCaseOrRule_FailsOnTheHit()
    {
        var alert = Hits.HighAlert();

        alert.RecordRepeat(Hits.HighOxygen(caseId: Guid.CreateVersion7())).ShouldFailOn("hit");
        alert.RecordRepeat(Hits.FastHeartRate()).ShouldFailOn("hit");
        alert.RepeatCount.ShouldBe(0);
    }

    [Fact]
    public void StopDeduplicating_KeepsEverythingElse()
    {
        var alert = Hits.HighAlert();

        alert.StopDeduplicating();

        alert.DeduplicationKey.ShouldBeNull();
        alert.Status.ShouldBe(AlertStatus.Open);
    }
}
