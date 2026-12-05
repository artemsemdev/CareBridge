namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// The demo caseload with fixed ids, <c>PT-900001</c> to <c>PT-900008</c> (docs/developer/demo-data.md): the same patients,
/// diagnoses, discharge dates, statuses and coordinator work as care management's demo seeder (<c>DemoCaseSeeder</c>), so
/// an environment the generator populated and one only the migrator seeded show the same caseload. The generator adds
/// their readings and alerts, the three story scenarios (<see cref="StoryScenarios"/>), tasks and appointments. The
/// values are written out, not random: the walkthrough and the video rely on them.
/// </summary>
internal static class FixedCaseload
{
    /// <summary>The hold reason of the on-hold case, as care management's seeder has it. Synthetic.</summary>
    public const string HoldReason = "The patient is staying with family out of state until next week.";

    /// <summary>The reason of the skipped milestone, as care management's seeder has it. Synthetic.</summary>
    public const string SkipReason = "The patient was seen by the endocrinology clinic on day six; a separate follow-up visit is not needed.";

    /// <summary>The fixed patients' references, in order.</summary>
    public static IReadOnlyList<string> PatientRefs { get; } =
        ["PT-900001", "PT-900002", "PT-900003", "PT-900004", "PT-900005", "PT-900006", "PT-900007", "PT-900008"];

    /// <summary>Builds the fixed patients for a day.</summary>
    /// <param name="today">The day the dataset is for.</param>
    /// <returns>The eight patients, in reference order.</returns>
    public static IReadOnlyList<DemoPatient> Build(DateOnly today) =>
    [
        HeartFailure(today),
        Copd(today),
        PostSurgical(today),
        Diabetes(today),
        MyocardialInfarction(today),
        Pneumonia(today),
        UrinaryTractInfection(today),
        Stroke(today),
    ];

    /// <summary><see cref="StoryScenarios.DeterioratingHeartFailure"/>.</summary>
    private static DemoPatient HeartFailure(DateOnly today)
    {
        const string patientRef = "PT-900001";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-2);
        var firstDay = discharged.AddDays(1);

        // Twice a day, as the heart-failure plan asks after a recent admission: the evening of discharge, then the next
        // morning and evening. 2.9 kg within 24 hours (trend.weight-gain, high) and 146 mm[Hg] (systolic, medium).
        (DateTimeOffset At, decimal Weight, decimal Systolic, decimal Diastolic, decimal HeartRate, decimal Spo2)[] readings =
        [
            (At(discharged, 19, 5), 84.6m, 128m, 80m, 76m, 96m),
            (At(firstDay, 7, 5), 85.9m, 134m, 84m, 82m, 95m),
            (At(firstDay, 19, 5), 87.5m, 146m, 88m, 94m, 94m),
        ];

        return new DemoPatient(
            patientRef,
            caseId,
            "I50.9",
            CarePlanTemplates.HeartFailure.Code,
            discharged,
            StoryScenarios.DeterioratingHeartFailure,
            Milestones(CarePlanTemplates.HeartFailure, discharged),
            [
                .. readings.SelectMany(reading => new[]
                {
                    Reading(caseId, VitalSign.BodyWeight, reading.Weight, reading.At),
                    Reading(caseId, VitalSign.SystolicBloodPressure, reading.Systolic, reading.At.AddMinutes(5)),
                    Reading(caseId, VitalSign.DiastolicBloodPressure, reading.Diastolic, reading.At.AddMinutes(5)),
                    Reading(caseId, VitalSign.HeartRate, reading.HeartRate, reading.At.AddMinutes(5)),
                    Reading(caseId, VitalSign.OxygenSaturation, reading.Spo2, reading.At.AddMinutes(6)),
                }),
            ],
            [
                new("trend.weight-gain", VitalSign.BodyWeight.Code, firstDay, firstDay, EpisodeHandling.LeaveOpen),
                new("threshold.systolic-blood-pressure", VitalSign.SystolicBloodPressure.Code, firstDay, firstDay, EpisodeHandling.LeaveOpen),
            ],
            [],
            [],
            DemoOutcome.Active);
    }

    /// <summary><see cref="StoryScenarios.CopdRecovery"/>.</summary>
    private static DemoPatient Copd(DateOnly today)
    {
        const string patientRef = "PT-900002";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-5);

        // Morning and evening from the pulse oximeter, from the evening of discharge to yesterday evening. The evening of
        // the first day and the next morning dip to 92 and 91 % (threshold.oxygen-saturation, high), then they recover.
        decimal[] spo2 = [95m, 96m, 92m, 91m, 94m, 95m, 96m, 95m, 96m];
        decimal[] heartRate = [86m, 85m, 96m, 99m, 90m, 86m, 84m, 85m, 84m];
        var readings = new List<DemoReading>();
        for (var index = 0; index < spo2.Length; index++)
        {
            // Index 0 is the evening of discharge; then morning, evening of each following day.
            var day = discharged.AddDays((index + 1) / 2);
            var at = index % 2 == 0 ? At(day, 20, 30) : At(day, 8, 30);
            readings.Add(Reading(caseId, VitalSign.OxygenSaturation, spo2[index], at));
            readings.Add(Reading(caseId, VitalSign.HeartRate, heartRate[index], at));
        }

        var dip = discharged.AddDays(1);
        return new DemoPatient(
            patientRef,
            caseId,
            "J44.1",
            CarePlanTemplates.Copd.Code,
            discharged,
            StoryScenarios.CopdRecovery,
            Milestones(CarePlanTemplates.Copd, discharged, completed: ["follow-up-call-48h", "inhaler-technique-education"]),
            readings,
            [
                new(
                    "threshold.oxygen-saturation",
                    VitalSign.OxygenSaturation.Code,
                    dip,
                    dip.AddDays(1),
                    EpisodeHandling.Resolve,
                    "Synthetic demo: inhaler technique reviewed by phone; the oxygen saturation was back to 95 % the next morning."),
            ],
            [],
            [
                new(
                    "specialist",
                    At(discharged.AddDays(7), 10, 30),
                    45,
                    "Synthetic Demo Clinic, pulmonology, room 2",
                    "pulmonology-follow-up"),
            ],
            DemoOutcome.Active);
    }

    /// <summary>
    /// <c>PT-900003</c>, after surgery: temperature and heart rate twice a day, from the evening of discharge to yesterday
    /// evening, all in range.
    /// </summary>
    private static DemoPatient PostSurgical(DateOnly today)
    {
        const string patientRef = "PT-900003";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-3);

        decimal[] temperature = [37.1m, 36.8m, 37.0m, 36.7m, 36.9m];
        decimal[] heartRate = [80m, 78m, 79m, 76m, 77m];
        var readings = new List<DemoReading>();
        for (var index = 0; index < temperature.Length; index++)
        {
            // Index 0 is the evening of discharge; then morning, evening of each following day, to yesterday evening.
            var day = discharged.AddDays((index + 1) / 2);
            var at = index % 2 == 0 ? At(day, 20, 0) : At(day, 8, 0);
            readings.Add(Reading(caseId, VitalSign.BodyTemperature, temperature[index], at));
            readings.Add(Reading(caseId, VitalSign.HeartRate, heartRate[index], at.AddMinutes(1)));
        }

        return new DemoPatient(
            patientRef,
            caseId,
            "Z48.812",
            CarePlanTemplates.PostSurgical.Code,
            discharged,
            Story: null,
            Milestones(CarePlanTemplates.PostSurgical, discharged, completed: ["wound-care-education", "follow-up-call-48h"]),
            readings,
            [],
            [new("Confirm the wound-care supplies were delivered", "Synthetic demo task. Call the patient and confirm the delivery arrived.", "medium", TaskPlan.Assign)],
            [],
            DemoOutcome.Active);
    }

    /// <summary><see cref="StoryScenarios.MissedReadings"/>.</summary>
    private static DemoPatient Diabetes(DateOnly today)
    {
        const string patientRef = "PT-900004";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-14);
        var lastDay = today.AddDays(-5);
        var low = discharged.AddDays(5);

        // Finger-stick glucose before meals, typed in by the coordinator during the daily call, and a morning weight from
        // the home scale, until five days ago; nothing since. One low reading on day five (threshold.blood-glucose, high).
        var readings = new List<DemoReading>();
        var day = discharged.AddDays(1);
        for (var index = 0; day <= lastDay; index++, day = day.AddDays(1))
        {
            readings.Add(Reading(caseId, VitalSign.BodyWeight, 96.0m + (index % 3 * 0.1m), At(day, 7, 0), "device"));
            readings.Add(Reading(caseId, VitalSign.BloodGlucose, 142m + (index % 4 * 6m), At(day, 7, 45), "manual"));
            readings.Add(Reading(caseId, VitalSign.BloodGlucose, day == low ? 64m : 168m - (index % 3 * 8m), At(day, 12, 45), "manual"));
            readings.Add(Reading(caseId, VitalSign.BloodGlucose, 155m + (index % 2 * 9m), At(day, 18, 45), "manual"));
        }

        return new DemoPatient(
            patientRef,
            caseId,
            "E11.65",
            CarePlanTemplates.General.Code,
            discharged,
            StoryScenarios.MissedReadings,
            Milestones(CarePlanTemplates.General, discharged, completed: ["initial-outreach", "first-home-reading"], skipped: "follow-up-appointment"),
            readings,
            [
                new(
                    "threshold.blood-glucose",
                    VitalSign.BloodGlucose.Code,
                    low,
                    low,
                    EpisodeHandling.Resolve,
                    "Synthetic demo: snack plan reviewed with the patient; no further low readings."),
            ],
            [new("Call the patient about missing glucose readings", "Synthetic demo task. No readings for several days: check the meter and the daily call.", "high", TaskPlan.Assign)],
            [new("labWork", At(today.AddDays(3), 9, 0), 15, "Synthetic Demo Lab, draw station 1", MilestoneCode: null)],
            DemoOutcome.Active);
    }

    /// <summary><c>PT-900005</c>, myocardial infarction, on hold three days after intake: blood pressure until then.</summary>
    private static DemoPatient MyocardialInfarction(DateOnly today)
    {
        const string patientRef = "PT-900005";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-9);

        var readings = new List<DemoReading>();
        for (var offset = 1; offset <= 3; offset++)
        {
            var at = At(discharged.AddDays(offset), 8, 0);
            readings.Add(Reading(caseId, VitalSign.SystolicBloodPressure, 124m + (offset * 2), at));
            readings.Add(Reading(caseId, VitalSign.DiastolicBloodPressure, 78m + offset, at));
            readings.Add(Reading(caseId, VitalSign.HeartRate, 70m + offset, at));
        }

        return new DemoPatient(
            patientRef,
            caseId,
            "I21.4",
            CarePlanTemplates.General.Code,
            discharged,
            Story: null,
            Milestones(CarePlanTemplates.General, discharged, completed: ["initial-outreach"]),
            readings,
            [],
            [],
            [],
            new DemoOutcome(CaseEnd.OnHold, HoldReason: HoldReason));
    }

    /// <summary><c>PT-900006</c>, pneumonia, readmitted six days after intake after two days of fever.</summary>
    private static DemoPatient Pneumonia(DateOnly today)
    {
        const string patientRef = "PT-900006";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var discharged = today.AddDays(-21);

        decimal[] temperature = [37.2m, 37.0m, 37.3m, 37.6m, 38.9m, 39.1m];
        var readings = new List<DemoReading>();
        for (var offset = 1; offset <= temperature.Length; offset++)
        {
            var at = At(discharged.AddDays(offset), 9, 0);
            readings.Add(Reading(caseId, VitalSign.BodyTemperature, temperature[offset - 1], at));
            readings.Add(Reading(caseId, VitalSign.OxygenSaturation, offset >= 5 ? 94m : 96m, at.AddMinutes(1)));
        }

        return new DemoPatient(
            patientRef,
            caseId,
            "J18.9",
            CarePlanTemplates.General.Code,
            discharged,
            Story: null,
            Milestones(CarePlanTemplates.General, discharged),
            readings,
            [
                new(
                    "threshold.body-temperature",
                    VitalSign.BodyTemperature.Code,
                    discharged.AddDays(5),
                    discharged.AddDays(6),
                    EpisodeHandling.Resolve,
                    "Synthetic demo: the patient was readmitted for the fever; follow-up continues after the new discharge."),
            ],
            [],
            [],
            new DemoOutcome(CaseEnd.Readmitted));
    }

    /// <summary><c>PT-900007</c>, urinary tract infection, closed with its goals met. No home readings.</summary>
    private static DemoPatient UrinaryTractInfection(DateOnly today) =>
        Unmonitored("PT-900007", "N39.0", today.AddDays(-40), new DemoOutcome(CaseEnd.Closed, ClosedOutcome: "goalsMet"));

    /// <summary><c>PT-900008</c>, cerebral infarction, closed because the patient declined follow-up. No home readings.</summary>
    private static DemoPatient Stroke(DateOnly today) =>
        Unmonitored("PT-900008", "I63.9", today.AddDays(-30), new DemoOutcome(CaseEnd.Closed, ClosedOutcome: "patientDeclined"));

    private static DemoPatient Unmonitored(string patientRef, string diagnosis, DateOnly discharged, DemoOutcome outcome)
    {
        var template = CarePlanTemplates.SelectFor(diagnosis);
        return new DemoPatient(
            patientRef,
            DemoCaseIds.CaseIdOf(patientRef),
            diagnosis,
            template.Code,
            discharged,
            Story: null,
            Milestones(template, discharged),
            [],
            [],
            [],
            [],
            outcome);
    }

    /// <summary>The plan's milestones: the listed ones completed or skipped, every other one left open.</summary>
    private static List<DemoMilestone> Milestones(CarePlanTemplate template, DateOnly discharged, string[]? completed = null, string? skipped = null) =>
    [
        .. template.Milestones.Select(milestone => milestone.Code switch
        {
            var code when completed?.Contains(code, StringComparer.Ordinal) == true => new DemoMilestone(code, discharged.AddDays(milestone.DueAfterDays), MilestonePlan.Complete),
            var code when code == skipped => new DemoMilestone(code, discharged.AddDays(milestone.DueAfterDays), MilestonePlan.Skip, SkipReason),
            var code => new DemoMilestone(code, discharged.AddDays(milestone.DueAfterDays), MilestonePlan.LeaveOpen),
        }),
    ];

    private static DemoReading Reading(Guid caseId, VitalSign sign, decimal value, DateTimeOffset at, string source = "device") =>
        new(caseId, sign.Code, sign.Round(value), sign.Unit, at, source);

    /// <summary>A time on a day, in UTC.</summary>
    internal static DateTimeOffset At(DateOnly day, int hour, int minute) => new(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);
}
