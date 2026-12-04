using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;
using CsCheck;

namespace Coordination.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the appointment: any sequence of lifecycle actions and missed checks
/// at any times follows the state machine, the booking rule and the missed-appointment policy, reports a miss at most once,
/// and never leaves a closed appointment; and any start and grace period put <c>missedAfter</c> the grace period after the
/// start. A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class AppointmentProperties
{
    private const long Iterations = 1_000;

    /// <summary>A step: an action (or, as <see langword="null"/>, a missed check at <c>missedAfter</c>), and the minutes since the last step.</summary>
    private static readonly Gen<(AppointmentAction? Action, int Minutes)> Steps =
        Gen.Select(Gen.Enum<AppointmentAction>().Nullable(0.3), Gen.Int[0, 24 * 60]);

    [Fact]
    public void AnySequence_FollowsTheStateMachine_AndReportsAMissAtMostOnce() =>
        Gen.Select(Steps.Array[0, 10], Gen.Int[1, 12 * 60]).Sample(
            (steps, graceMinutes) =>
            {
                var policy = new MissedAppointmentPolicy(TimeSpan.FromMinutes(graceMinutes));
                var appointment = Synthetic.ProposedAppointment();
                var status = AppointmentStatus.Proposed;
                var misses = 0;
                var now = Synthetic.Now;

                foreach (var (action, minutes) in steps)
                {
                    now = now.AddMinutes(minutes);
                    if (action is not { } move)
                    {
                        var missedAfter = appointment.MissedAfter ?? Synthetic.AppointmentStart;
                        var wasMissed = appointment.MissedAt is not null;
                        var outcome = appointment.DetectMissed(missedAfter, now);

                        var recorded = outcome.Value is MissRecorded;
                        recorded.ShouldBe(!wasMissed && status == AppointmentStatus.Booked && now >= missedAfter);
                        if (wasMissed)
                        {
                            outcome.Value.ShouldBeOfType<AlreadyMissed>();
                        }

                        misses += recorded ? 1 : 0;
                        appointment.DomainEvents.Count.ShouldBe(recorded ? 1 : 0);
                    }
                    else
                    {
                        var target = Appointment.TargetStatus(status, move);
                        var late = move == AppointmentAction.Book && appointment.ScheduledAt <= now;
                        var missesNow = move == AppointmentAction.MarkNoShow && target is not null && appointment.MissedAt is null;
                        var result = appointment.Apply(move, Synthetic.Cora, policy, now);

                        switch (result.Error)
                        {
                            case null:
                                target.ShouldNotBeNull();
                                late.ShouldBeFalse();
                                appointment.DomainEvents.Count.ShouldBe(missesNow ? 2 : 1);
                                misses += missesNow ? 1 : 0;
                                status = target.Value;
                                break;
                            case DomainError.InvalidTransition:
                                target.ShouldBeNull();
                                appointment.DomainEvents.ShouldBeEmpty();
                                break;
                            case DomainError.RuleViolated { Rule: "appointment.start-in-the-past" }:
                                late.ShouldBeTrue();
                                target.ShouldNotBeNull();
                                appointment.DomainEvents.ShouldBeEmpty();
                                break;
                            default:
                                throw new ShouldAssertException($"Unexpected {result.Error}.");
                        }
                    }

                    appointment.DequeueDomainEvents();
                    appointment.Status.ShouldBe(status);
                    misses.ShouldBeLessThanOrEqualTo(1);
                    (appointment.MissedAt is not null).ShouldBe(misses == 1);
                    (appointment.BookedAt is not null).ShouldBe(appointment.MissedAfter is not null);
                    (appointment.CompletedBy is not null).ShouldBe(status == AppointmentStatus.Completed);
                    (appointment.CanceledBy is not null).ShouldBe(status == AppointmentStatus.Canceled);
                    (appointment.NoShowBy is not null).ShouldBe(status == AppointmentStatus.NoShow);
                    appointment.IsClosed.ShouldBe(status is AppointmentStatus.Completed or AppointmentStatus.Canceled or AppointmentStatus.NoShow);
                    if (appointment.MissedAfter is { } after)
                    {
                        after.ShouldBe(Synthetic.AppointmentStart + policy.GracePeriod);
                    }
                }
            },
            iter: Iterations);

    [Fact]
    public void AnyStartAndGrace_MissedAfterIsTheGraceAfterTheStart_AndOverdueFromThen() =>
        Gen.Select(Gen.Int[1, 365 * 24 * 60], Gen.Int[1, 7 * 24 * 60]).Sample(
            (startMinutes, graceMinutes) =>
            {
                var start = Synthetic.Now.AddMinutes(startMinutes);
                var policy = new MissedAppointmentPolicy(TimeSpan.FromMinutes(graceMinutes));
                var appointment = Appointment.Propose(Synthetic.CaseId, AppointmentType.FollowUp, start, null, null, null, Synthetic.Now)
                    .ShouldSucceed();

                appointment.Book(Synthetic.Cora, policy, Synthetic.Now).ShouldSucceed();

                policy.IsValid.ShouldBeTrue();
                appointment.MissedAfter.ShouldBe(start.AddMinutes(graceMinutes));
                appointment.IsOverdue(start.AddMinutes(graceMinutes).AddTicks(-1)).ShouldBeFalse();
                appointment.IsOverdue(start.AddMinutes(graceMinutes)).ShouldBeTrue();
            },
            iter: Iterations);

    [Fact]
    public void AnyStart_IsAcceptedExactlyWithinAYearAhead() =>
        Gen.Int[-600, (int)Appointment.MaxScheduledAhead.TotalMinutes + 600].Sample(
            minutes =>
            {
                var start = Synthetic.Now.AddMinutes(minutes);
                var result = Appointment.Propose(Synthetic.CaseId, AppointmentType.LabWork, start, null, null, null, Synthetic.Now);

                result.IsSuccess.ShouldBe(minutes > 0 && start <= Synthetic.Now + Appointment.MaxScheduledAhead);
            },
            iter: Iterations);
}
