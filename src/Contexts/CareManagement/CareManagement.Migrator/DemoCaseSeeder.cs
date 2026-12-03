using CareBridge.BuildingBlocks.Data.Seeding;
using CareManagement.Api.Features.OpenCase;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Policies;
using CareManagement.Domain.Templates;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Migrator;

/// <summary>
/// Seeds a small synthetic caseload for the local demo (ADR-010: synthetic data only): <see cref="Cases"/>, across every
/// status a case reaches after intake. The patient references are <c>PT-9000xx</c> surrogates and the diagnoses
/// plausible ICD-10-CM codes; nothing refers to a real person. Each case is opened through the same intake steps as
/// <c>POST /api/v1/cases</c> (<see cref="CaseIntake"/>), so it has an active care plan, and then moved through the
/// domain's own commands and <see cref="CaseLifecyclePolicy"/>. Dates count back from the migrator's clock, so the
/// discharge dates are always within the last year and the milestones fall due around today. Coordinators have already
/// worked the follow-up cases: the listed milestones became due and were completed (or one skipped) on their due dates,
/// and the API's milestone scheduler moves the rest on its first run, so the demo shows due and missed milestones too.
/// </summary>
/// <remarks>
/// <para>
/// The cases have fixed ids (<see cref="CaseIdOf"/>): <c>PT-900001</c> is <c>0190d000-0000-7000-8000-000000900001</c>.
/// Monitoring's demo readings and the device simulator (tools/DeviceSimulator) use the same ids as literals, because no
/// context references another's projects; docs/developer/demo-data.md is the one list of them. Change them there and in
/// every copy together.
/// </para>
/// <para>
/// Idempotent: it does nothing when the table already has a case, because the migrator runs on every start. Seeders run
/// in the migrator only, after the migrations, and publish no integration events: seed data is not a business fact.
/// </para>
/// </remarks>
internal sealed class DemoCaseSeeder(CarePlanTemplateCatalog templates, TimeProvider timeProvider) : ISeeder<CareManagementDbContext>
{
    /// <summary>
    /// The seeded cases: patient reference, primary diagnosis, days since discharge, what happened afterwards, with how
    /// many days after intake it happened, and the milestones coordinators completed or skipped before that.
    /// </summary>
    public static IReadOnlyList<DemoCase> Cases { get; } =
    [
        new("PT-900001", "I50.9", DaysSinceDischarge: 2, CaseStatus.Active),
        new("PT-900002", "J44.1", DaysSinceDischarge: 5, CaseStatus.Active, Completed: ["follow-up-call-48h", "inhaler-technique-education"]),
        new("PT-900003", "Z48.812", DaysSinceDischarge: 3, CaseStatus.Active, Completed: ["wound-care-education", "follow-up-call-48h"]),
        new("PT-900004", "E11.65", DaysSinceDischarge: 14, CaseStatus.Active, Completed: ["initial-outreach", "first-home-reading"], Skipped: "follow-up-appointment"),
        new("PT-900005", "I21.4", DaysSinceDischarge: 9, CaseStatus.OnHold, DaysAfterIntake: 3, Completed: ["initial-outreach"]),
        new("PT-900006", "J18.9", DaysSinceDischarge: 21, CaseStatus.Readmitted, DaysAfterIntake: 6),
        new("PT-900007", "N39.0", DaysSinceDischarge: 40, CaseStatus.Closed, DaysAfterIntake: 35, CaseOutcome.GoalsMet),
        new("PT-900008", "I63.9", DaysSinceDischarge: 30, CaseStatus.Closed, DaysAfterIntake: 10, CaseOutcome.PatientDeclined),
    ];

    /// <summary>
    /// The fixed demo case id of a synthetic patient (docs/developer/demo-data.md): <c>0190d000-0000-7000-8000-</c> and the
    /// reference's six digits padded to twelve. <c>PT-900001</c> is <c>0190d000-0000-7000-8000-000000900001</c>.
    /// </summary>
    /// <param name="patientRef">The synthetic patient reference, <c>PT-</c> and six digits.</param>
    /// <returns>The case id.</returns>
    public static Guid CaseIdOf(string patientRef)
    {
        ArgumentNullException.ThrowIfNull(patientRef);
        return Guid.Parse($"0190d000-0000-7000-8000-{patientRef["PT-".Length..].PadLeft(12, '0')}");
    }

    /// <summary>The hold reason of the seeded on-hold case. Synthetic.</summary>
    public const string HoldReason = "The patient is staying with family out of state until next week.";

    /// <summary>The reason of the seeded skipped milestone. Synthetic.</summary>
    public const string SkipReason = "The patient was seen by the endocrinology clinic on day six; a separate follow-up visit is not needed.";

    /// <inheritdoc />
    public async Task SeedAsync(CareManagementDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (await context.Cases.AnyAsync(cancellationToken))
        {
            return;
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        foreach (var demo in Cases)
        {
            var (@case, plan) = Open(demo, today);
            context.Cases.Add(@case);
            context.CarePlans.Add(plan);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private (Case Case, CarePlan Plan) Open(DemoCase demo, DateOnly today)
    {
        var discharged = today.AddDays(-demo.DaysSinceDischarge);

        // Opened the morning after discharge, at 09:00 UTC, and moved on at 15:00 UTC on a later day.
        var openedAt = At(discharged.AddDays(1), 9);
        var movedAt = At(discharged.AddDays(1 + demo.DaysAfterIntake), 15);

        var opened = Expect(CaseIntake.Open(
            Expect(PatientRef.Create(demo.PatientRef)),
            Expect(DiagnosisCode.Create(demo.PrimaryDiagnosis)),
            Expect(DischargeDate.Create(discharged, openedAt)),
            templates,
            openedAt,
            CaseIdOf(demo.PatientRef)));
        var (@case, plan) = (opened.Case, opened.CarePlan);
        Work(demo, plan, openedAt);

        _ = demo.Status switch
        {
            CaseStatus.Active => default,
            CaseStatus.OnHold => Expect(@case.PutOnHold(Expect(Reason.Create(HoldReason)), movedAt)),
            CaseStatus.Readmitted => Expect(CaseLifecyclePolicy.MarkCaseReadmitted(@case, plan, movedAt)),
            CaseStatus.Closed => Expect(CaseLifecyclePolicy.CloseCase(@case, plan, demo.Outcome ?? CaseOutcome.GoalsMet, movedAt)),
            _ => throw new InvalidOperationException($"A seeded case cannot end in {demo.Status}."),
        };

        return (@case, plan);
    }

    /// <summary>
    /// The coordinators' work before the case moved on: each listed milestone became due at 00:15 UTC on its due date
    /// (the scheduler's first run that day) and was completed or skipped at 11:00 UTC, but never before intake.
    /// </summary>
    private static void Work(DemoCase demo, CarePlan plan, DateTimeOffset openedAt)
    {
        foreach (var milestone in plan.Milestones.Where(milestone => (demo.Completed ?? []).Contains(milestone.Code) || milestone.Code == demo.Skipped))
        {
            var becameDue = At(milestone.DueDate, 0).AddMinutes(15);
            var resolved = At(milestone.DueDate, 11) < openedAt ? openedAt.AddHours(2) : At(milestone.DueDate, 11);
            _ = Expect(plan.MarkMilestoneDue(milestone.Id, becameDue < openedAt ? openedAt : becameDue));
            if (milestone.Code == demo.Skipped)
            {
                _ = Expect(plan.SkipMilestone(milestone.Id, Expect(Reason.Create(SkipReason)), resolved));
            }
            else if (plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, resolved).Value is not CompletionRecorded)
            {
                throw new InvalidOperationException($"The demo seed data is invalid: {milestone.Code} of {demo.PatientRef} cannot be completed.");
            }
        }
    }

    private static DateTimeOffset At(DateOnly date, int hour) => new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    // The seed data is constant and valid, so a refusal is a programming error that fails the migrator (exit code 1).
    private static T Expect<T>(Result<T> result)
        where T : notnull => result switch
        {
            T value => value,
            DomainError error => throw new InvalidOperationException($"The demo seed data is invalid: {error}."),
        };
}

/// <summary>One seeded case.</summary>
/// <param name="PatientRef">The synthetic patient reference.</param>
/// <param name="PrimaryDiagnosis">The ICD-10-CM code.</param>
/// <param name="DaysSinceDischarge">How many days before today the patient was discharged.</param>
/// <param name="Status">The status the case ends in.</param>
/// <param name="DaysAfterIntake">How many days after intake the case reached that status (not for Active).</param>
/// <param name="Outcome">The outcome of a Closed case.</param>
/// <param name="Completed">The codes of the milestones coordinators completed; due before today.</param>
/// <param name="Skipped">The code of a milestone a coordinator skipped; due before today.</param>
internal sealed record DemoCase(
    string PatientRef,
    string PrimaryDiagnosis,
    int DaysSinceDischarge,
    CaseStatus Status,
    int DaysAfterIntake = 0,
    CaseOutcome? Outcome = null,
    IReadOnlyList<string>? Completed = null,
    string? Skipped = null);
