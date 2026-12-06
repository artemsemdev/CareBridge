using CsCheck;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the alert lifecycle and de-duplication: any sequence of triage
/// actions follows the state machine and records exactly the facts it allows; any stream of hits of one rule for one case,
/// with retries and late arrivals, leaves at most one alert absorbing repeats, every observation in exactly one alert,
/// and every repeat within the window of its alert. A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class AlertProperties
{
    private const long Iterations = 1_000;

    private static readonly TimeSpan Sla = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    private static readonly ResolutionNote Note = ResolutionNote.Create("Synthetic note.").ShouldSucceed();

    /// <summary>A triage action and how many minutes after the previous one it happens.</summary>
    private static readonly Gen<(AlertAction Action, int Minutes)> Steps =
        Gen.Select(Gen.Enum<AlertAction>(), Gen.Int[0, 20]);

    /// <summary>A hit: whether it is Critical, how many hours after the previous one, and whether it is a retry of an earlier hit.</summary>
    private static readonly Gen<(bool Critical, int Hours, int Retry)> HitSteps =
        Gen.Select(Gen.Bool, Gen.Int[0, 30], Gen.Int[-3, 4]);

    [Fact]
    public void AnyActionSequence_FollowsTheStateMachine() =>
        Gen.Select(Gen.Bool, Steps.Array[0, 8]).Sample((critical, steps) =>
        {
            var alert = critical ? Hits.CriticalAlert() : Hits.HighAlert();
            var status = AlertStatus.Open;
            var now = Synthetic.Now;
            var acknowledged = false;
            DateTimeOffset? escalatedAt = null;
            var events = 0;

            foreach (var (action, minutes) in steps)
            {
                now = now.AddMinutes(minutes);
                var target = Alert.TargetStatus(status, action);
                switch (action)
                {
                    case AlertAction.Acknowledge:
                        (alert.Acknowledge("synthetic-persona-cora", now).Error is null).ShouldBe(target is not null);
                        acknowledged |= target is not null;
                        break;
                    case AlertAction.Resolve:
                        (alert.Resolve(Note, "synthetic-persona-dr-lee", now).Error is null).ShouldBe(target is not null);
                        break;
                    case AlertAction.Escalate:
                        var result = alert.Escalate(Sla, now).Value;
                        var expectEscalation = escalatedAt is null && target is not null && critical && now >= Synthetic.Now + Sla;
                        (result is EscalationRecorded).ShouldBe(expectEscalation, $"escalating at +{now - Synthetic.Now}");
                        if (expectEscalation)
                        {
                            escalatedAt = now;
                            events++;
                        }

                        break;
                }

                if (action != AlertAction.Escalate && target is not null)
                {
                    events++;
                }

                status = target ?? status;
                alert.Status.ShouldBe(status);
            }

            (alert.AcknowledgedAt is not null).ShouldBe(acknowledged);
            (alert.ResolvedAt is not null).ShouldBe(status == AlertStatus.Resolved);
            alert.EscalatedAt.ShouldBe(escalatedAt);
            alert.DomainEvents.Count.ShouldBe(events);
            if (status == AlertStatus.Resolved)
            {
                alert.DeduplicationKey.ShouldBeNull();
            }
        }, iter: Iterations);

    [Fact]
    public void AnyHitStream_KeepsOneCurrentAlert_AndEveryObservationInOneAlert() =>
        HitSteps.Array[1, 12].Sample(steps =>
        {
            var alerts = new List<Alert>();
            var hits = new List<RuleHit>();
            var now = Synthetic.Now;

            foreach (var (critical, hours, retry) in steps)
            {
                // A retry delivers an earlier hit again (the evaluation was retried); otherwise a new reading arrives.
                RuleHit hit;
                if (retry > 0 && hits.Count > 0)
                {
                    hit = hits[retry % hits.Count];
                }
                else
                {
                    now = now.AddHours(hours);
                    hit = critical ? Hits.CriticalOxygen(now) : Hits.HighOxygen(now);
                    hits.Add(hit);
                }

                var current = alerts.SingleOrDefault(alert => alert.DeduplicationKey is not null);
                var alreadyAlerted = alerts.Any(alert => alert.HasSeen(hit.ObservationId));
                switch (AlertDeduplication.Decide(hit, current, alreadyAlerted, Window).Value)
                {
                    case RaiseNewAlert raise:
                        raise.Supersedes?.StopDeduplicating();
                        alerts.Add(Alert.Raise(hit));
                        break;
                    case RepeatOfAlert repeat:
                        repeat.Alert.RecordRepeat(hit).ShouldSucceed();
                        (hit.EvaluatedAt - repeat.Alert.RaisedAt).ShouldBeLessThanOrEqualTo(Window);
                        ((int)hit.Severity).ShouldBeLessThanOrEqualTo((int)repeat.Alert.Severity);
                        break;
                    case DuplicateHit:
                        alreadyAlerted.ShouldBeTrue();
                        break;
                }

                alerts.Count(alert => alert.DeduplicationKey is not null).ShouldBeLessThanOrEqualTo(1);
            }

            var held = alerts.SelectMany(alert => alert.ObservationIds).ToList();
            held.ShouldBe(hits.Select(hit => hit.ObservationId), ignoreOrder: true);
            alerts.Sum(alert => alert.RepeatCount + 1).ShouldBe(hits.Count);
            alerts.Count(alert => alert.DeduplicationKey is not null).ShouldBe(1);
        }, iter: Iterations);

    [Fact]
    public void AnyLateReading_RaisesAtTheEvaluationAndKeepsItsOwnTime_AndTheSlaCountsFromTheRaise() =>
        Gen.Select(Gen.Int[0, 365 * 24 * 60], Gen.Bool).Sample((minutesLate, critical) =>
        {
            var takenAt = Synthetic.Now.AddMinutes(-minutesLate);
            var reading = Readings.Of(ObservationType.OxygenSaturation, critical ? 86m : 92m, takenAt);
            var hit = Hits.OxygenRule.Evaluate(reading, Synthetic.Now).ShouldNotBeNull();

            var alert = Alert.Raise(hit);

            alert.EffectiveAt.ShouldBe(takenAt);
            alert.RaisedAt.ShouldBe(Synthetic.Now);
            alert.EscalationDueAt(Sla).ShouldBe(critical ? Synthetic.Now + Sla : null);
            alert.DequeueDomainEvents();
            alert.Escalate(Sla, Synthetic.Now).Value.ShouldNotBeOfType<EscalationRecorded>("an alert is never escalated as it is raised");
        }, iter: Iterations);

    [Fact]
    public void AnyNote_IsAcceptedExactlyWhenItsTrimmedLengthIsFrom1To1000() =>
        Gen.Select(Gen.Int[0, 1_100], Gen.Int[0, 3], Gen.Int[0, 3]).Sample((length, before, after) =>
        {
            var value = new string(' ', before) + new string('n', length) + new string('\t', after);

            var accepted = ResolutionNote.Create(value).Error is null;

            accepted.ShouldBe(length is >= 1 and <= ResolutionNote.MaxLength);
        }, iter: Iterations);
}
