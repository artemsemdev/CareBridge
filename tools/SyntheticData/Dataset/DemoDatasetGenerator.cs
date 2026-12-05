using Bogus;

namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// Builds the synthetic demo dataset (#99, ADR-010) without I/O: the fixed caseload (<see cref="FixedCaseload"/>) and
/// <see cref="DefaultGeneratedPatients"/> generated patients, <c>PT-900101</c> onward, discharged over the last
/// <see cref="HistoryDays"/> days across every care-plan template, with their home readings, the episodes that raise
/// alerts, the coordinators' milestone work, tasks, appointments and how each case ends.
/// </summary>
/// <remarks>
/// <para>
/// Deterministic: Bogus' <see cref="Randomizer"/> with a local seed per patient, mixed from the dataset's seed and the
/// patient's number, so the same seed and day give the same dataset, and one patient does not change when another is
/// added. Nothing reads the clock: every date counts back from the day passed in.
/// </para>
/// <para>
/// Everything is visibly synthetic: <c>PT-</c> references only, no names, free text that says "Synthetic demo", clinics
/// called "Synthetic Demo Clinic". Baseline readings stay inside every monitoring rule's limits with a margin; only the
/// episodes cross one, so the alerts the dataset raises are the ones it plans.
/// </para>
/// </remarks>
internal static class DemoDatasetGenerator
{
    /// <summary>The default seed (the issue number of the generator, as the device simulator's is #73).</summary>
    public const int DefaultSeed = 99;

    /// <summary>How far back the generated discharges and readings reach, in days.</summary>
    public const int HistoryDays = 30;

    /// <summary>The default number of generated patients: about 60 cases with the fixed caseload.</summary>
    public const int DefaultGeneratedPatients = 52;

    /// <summary>The most generated patients, <c>PT-900101</c> to <c>PT-900999</c>.</summary>
    public const int MaxGeneratedPatients = 899;

    private static readonly Diagnosis[] Diagnoses =
    [
        new("I50.9", Profile.HeartFailure, 6),
        new("I50.23", Profile.HeartFailure, 3),
        new("I11.0", Profile.HeartFailure, 3),
        new("J44.1", Profile.Copd, 5),
        new("J44.0", Profile.Copd, 3),
        new("J43.9", Profile.Copd, 2),
        new("Z48.812", Profile.PostSurgical, 4),
        new("Z47.1", Profile.PostSurgical, 4),
        new("Z48.815", Profile.PostSurgical, 2),
        new("E11.65", Profile.Diabetes, 4),
        new("E11.9", Profile.Diabetes, 3),
        new("I21.4", Profile.Cardiac, 3),
        new("I63.9", Profile.Cardiac, 2),
        new("J18.9", Profile.Infection, 3),
        new("N39.0", Profile.Infection, 2),
    ];

    private static readonly (string Title, string Description, string Priority)[] TaskTemplates =
    [
        ("Confirm pharmacy pickup of discharge medications", "Synthetic demo task. Call the patient and confirm the prescriptions were collected.", "medium"),
        ("Arrange a home health nursing visit", "Synthetic demo task. Book the first home visit with the home health agency.", "high"),
        ("Schedule transport to the follow-up visit", "Synthetic demo task. Book the patient's ride to the clinic.", "low"),
        ("Send the discharge education packet", "Synthetic demo task. Post or e-mail the education material the plan lists.", "low"),
        ("Check in after a missed call", "Synthetic demo task. The patient missed the scheduled call; try again today.", "medium"),
        ("Verify the home monitoring device is paired", "Synthetic demo task. Walk the patient through pairing the device with the app.", "medium"),
    ];

    private static readonly string[] SkipReasons =
    [
        "Synthetic demo: covered during the clinic visit the same week.",
        "Synthetic demo: the patient's specialist already did this before discharge.",
        "Synthetic demo: not needed after the care team's review.",
    ];

    private static readonly string[] HoldReasons =
    [
        "Synthetic demo: the patient is travelling for a family event and asked to pause the calls.",
        "Synthetic demo: the patient is in a short respite stay; follow-up resumes on return.",
    ];

    private static readonly string[] ResolutionNotes =
    [
        "Synthetic demo: reviewed with the patient by phone; readings back in range.",
        "Synthetic demo: medication adjusted by the clinician; no further action needed.",
        "Synthetic demo: repeat reading in range; the patient feels well.",
    ];

    private static readonly int[] QuarterHours = [0, 15, 30, 45];

    private static readonly int[] HalfHours = [0, 30];

    private static readonly int[] VisitMinutes = [30, 45];

    private static readonly string[] ClosedOutcomes = ["goalsMet", "goalsMet", "goalsMet", "careTransferred", "lostToFollowUp"];

    /// <summary>Builds the dataset.</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="today">The day the dataset is for.</param>
    /// <param name="generatedPatients">How many patients to generate besides the fixed caseload, 0 to <see cref="MaxGeneratedPatients"/>.</param>
    /// <returns>The dataset.</returns>
    public static DemoDataset Generate(int seed, DateOnly today, int generatedPatients = DefaultGeneratedPatients)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(generatedPatients);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(generatedPatients, MaxGeneratedPatients);

        var patients = new List<DemoPatient>(FixedCaseload.Build(today));
        for (var number = 1; number <= generatedPatients; number++)
        {
            patients.Add(GeneratePatient(new Randomizer(Mix(seed, number)), number, today));
        }

        return new DemoDataset(seed, today, patients);
    }

    /// <summary>
    /// The local seed of one patient: SplitMix64 over the dataset's seed and the patient's number, so the streams of two
    /// patients are unrelated and the same in every process (unlike <see cref="HashCode"/>, which is randomized).
    /// </summary>
    /// <param name="seed">The dataset's seed.</param>
    /// <param name="stream">The patient's number.</param>
    /// <returns>A non-negative seed.</returns>
    internal static int Mix(int seed, int stream)
    {
        unchecked
        {
            var z = ((ulong)(uint)seed << 32 | (uint)stream) + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (int)(z & 0x7FFF_FFFF);
        }
    }

    private static DemoPatient GeneratePatient(Randomizer random, int number, DateOnly today)
    {
        var patientRef = $"PT-{900100 + number:D6}";
        var caseId = DemoCaseIds.CaseIdOf(patientRef);
        var diagnosis = random.WeightedRandom(Diagnoses, [.. Diagnoses.Select(candidate => (float)candidate.Weight)]);
        var template = CarePlanTemplates.SelectFor(diagnosis.Code);
        var discharged = today.AddDays(-random.Number(1, HistoryDays));
        var daysSince = today.DayNumber - discharged.DayNumber;

        var outcome = Outcome(random, daysSince);

        // Readings run from the day after discharge to yesterday, or stop a few days before a case ended.
        var lastDay = outcome.Status switch
        {
            CaseEnd.Closed or CaseEnd.Readmitted => today.AddDays(-Math.Min(random.Number(1, 4), daysSince - 1)),
            CaseEnd.OnHold => today.AddDays(-Math.Min(random.Number(2, 5), daysSince - 1)),
            _ => today.AddDays(-1),
        };
        var monitored = random.Bool(0.85f) && lastDay > discharged;
        var episode = monitored ? Episode(random, diagnosis.Profile, discharged, lastDay, today) : null;
        var readings = monitored ? Readings(random, caseId, diagnosis.Profile, discharged.AddDays(1), lastDay, episode) : [];

        var milestones = Milestones(random, template, discharged, today);
        var tasks = outcome.Status == CaseEnd.Active && random.Bool(0.25f) ? [Task(random)] : new List<DemoTask>();
        var appointments = outcome.Status == CaseEnd.Active ? Appointments(random, template, discharged, today) : [];

        return new DemoPatient(
            patientRef,
            caseId,
            diagnosis.Code,
            template.Code,
            discharged,
            Story: null,
            milestones,
            readings,
            episode is null ? [] : [episode.Episode],
            tasks,
            appointments,
            outcome);
    }

    private static DemoOutcome Outcome(Randomizer random, int daysSince)
    {
        if (daysSince >= 21 && random.Bool(0.3f))
        {
            return new DemoOutcome(CaseEnd.Closed, ClosedOutcome: random.ArrayElement(ClosedOutcomes));
        }

        if (daysSince >= 4 && random.Bool(0.06f))
        {
            return new DemoOutcome(CaseEnd.Readmitted);
        }

        if (daysSince >= 4 && random.Bool(0.07f))
        {
            return new DemoOutcome(CaseEnd.OnHold, HoldReason: random.ArrayElement(HoldReasons));
        }

        return DemoOutcome.Active;
    }

    /// <summary>
    /// The milestones due before today: most completed, a few skipped with a reason, the rest left for the milestone
    /// scheduler to mark missed, which raises missed-milestone alerts. The ones due today or later stay pending.
    /// </summary>
    private static List<DemoMilestone> Milestones(Randomizer random, CarePlanTemplate template, DateOnly discharged, DateOnly today) =>
    [
        .. template.Milestones.Select(milestone =>
        {
            var due = discharged.AddDays(milestone.DueAfterDays);
            if (due >= today)
            {
                return new DemoMilestone(milestone.Code, due, MilestonePlan.LeaveOpen);
            }

            var roll = random.Double();
            return roll switch
            {
                < 0.82 => new DemoMilestone(milestone.Code, due, MilestonePlan.Complete),
                < 0.88 => new DemoMilestone(milestone.Code, due, MilestonePlan.Skip, random.ArrayElement(SkipReasons)),
                _ => new DemoMilestone(milestone.Code, due, MilestonePlan.LeaveOpen),
            };
        }),
    ];

    private static DemoTask Task(Randomizer random)
    {
        var (title, description, priority) = random.ArrayElement(TaskTemplates);
        var roll = random.Double();
        var plan = roll switch
        {
            < 0.4 => TaskPlan.Complete,
            < 0.7 => TaskPlan.Assign,
            _ => TaskPlan.LeaveOpen,
        };
        return new DemoTask(title, description, priority, plan);
    }

    /// <summary>
    /// The appointments of an active case: a visit for each appointment milestone due in the next three weeks, on its due
    /// date (tomorrow at the earliest), and now and then lab work in the next ten days.
    /// </summary>
    private static List<DemoAppointment> Appointments(Randomizer random, CarePlanTemplate template, DateOnly discharged, DateOnly today)
    {
        var appointments = new List<DemoAppointment>();
        foreach (var milestone in template.Milestones.Where(milestone => milestone.IsAppointment))
        {
            var due = discharged.AddDays(milestone.DueAfterDays);
            if (due < today || due > today.AddDays(21))
            {
                continue;
            }

            var day = due > today ? due : today.AddDays(1);
            var (type, location) = template.Code switch
            {
                "heart-failure" => ("specialist", $"Synthetic Demo Clinic, cardiology, room {random.Number(1, 6)}"),
                "copd" => ("specialist", $"Synthetic Demo Clinic, pulmonology, room {random.Number(1, 4)}"),
                "post-surgical" => ("followUp", $"Synthetic Demo Clinic, surgery, room {random.Number(1, 5)}"),
                _ => ("followUp", $"Synthetic Demo Clinic, primary care, room {random.Number(1, 8)}"),
            };
            appointments.Add(new DemoAppointment(type, FixedCaseload.At(day, random.Number(9, 15), random.ArrayElement(QuarterHours)), random.ArrayElement(VisitMinutes), location, milestone.Code));
        }

        if (random.Bool(0.2f))
        {
            appointments.Add(new DemoAppointment(
                "labWork",
                FixedCaseload.At(today.AddDays(random.Number(2, 10)), random.Number(8, 11), random.ArrayElement(HalfHours)),
                15,
                $"Synthetic Demo Lab, draw station {random.Number(1, 3)}",
                MilestoneCode: null));
        }

        return appointments;
    }

    /// <summary>
    /// The one episode of a monitored patient, if any (about three in ten): readings that cross a rule on one or two days,
    /// with the handling the episode's age calls for: resolved when it ended four or more days ago, acknowledged when two
    /// or three, left open when it was yesterday.
    /// </summary>
    private static PlannedEpisode? Episode(Randomizer random, Profile profile, DateOnly discharged, DateOnly lastDay, DateOnly today)
    {
        var firstDay = discharged.AddDays(1);
        if (!random.Bool(0.3f) || lastDay < firstDay.AddDays(1))
        {
            return null;
        }

        var kind = profile switch
        {
            Profile.HeartFailure => random.Bool(0.6f) ? EpisodeKind.WeightGain : EpisodeKind.HighSystolic,
            Profile.Copd => EpisodeKind.LowOxygen,
            Profile.PostSurgical or Profile.Infection => EpisodeKind.Fever,
            Profile.Diabetes => random.Bool(0.6f) ? EpisodeKind.HighGlucose : EpisodeKind.LowGlucose,
            _ => EpisodeKind.HighSystolic,
        };

        // Two days for a trend (the rise needs a day to build), one or two for a threshold.
        var length = kind == EpisodeKind.WeightGain ? 2 : random.Number(1, 2);
        var start = firstDay.AddDays(random.Number(0, lastDay.DayNumber - firstDay.DayNumber - (length - 1)));
        var end = start.AddDays(length - 1);
        var age = today.DayNumber - end.DayNumber;
        var handling = age switch
        {
            >= 4 => EpisodeHandling.Resolve,
            >= 2 => EpisodeHandling.Acknowledge,
            _ => EpisodeHandling.LeaveOpen,
        };

        var (ruleId, sign) = kind switch
        {
            EpisodeKind.WeightGain => ("trend.weight-gain", VitalSign.BodyWeight),
            EpisodeKind.HighSystolic => ("threshold.systolic-blood-pressure", VitalSign.SystolicBloodPressure),
            EpisodeKind.LowOxygen => ("threshold.oxygen-saturation", VitalSign.OxygenSaturation),
            EpisodeKind.Fever => ("threshold.body-temperature", VitalSign.BodyTemperature),
            _ => ("threshold.blood-glucose", VitalSign.BloodGlucose),
        };
        var note = handling == EpisodeHandling.Resolve ? random.ArrayElement(ResolutionNotes) : null;

        return new PlannedEpisode(kind, new DemoEpisode(ruleId, sign.Code, start, end, handling, note));
    }

    /// <summary>
    /// The readings of a profile from <paramref name="firstDay"/> to <paramref name="lastDay"/>: a baseline per patient with
    /// a device's noise, inside every rule's limits, about one reading in twelve missed, and the episode's readings across
    /// its rule.
    /// </summary>
    private static List<DemoReading> Readings(Randomizer random, Guid caseId, Profile profile, DateOnly firstDay, DateOnly lastDay, PlannedEpisode? episode)
    {
        var baseline = new Baseline(
            Weight: random.Decimal(62m, 108m),
            Systolic: random.Decimal(114m, 130m),
            Diastolic: random.Decimal(68m, 80m),
            HeartRate: random.Decimal(66m, 86m),
            Oxygen: random.Number(95, 97),
            Glucose: random.Decimal(115m, 165m),
            Temperature: random.Decimal(36.4m, 37.0m));

        var readings = new List<DemoReading>();
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            var inEpisode = episode is not null && day >= episode.Episode.Start && day <= episode.Episode.End;
            var episodeDay = inEpisode ? day.DayNumber - episode!.Episode.Start.DayNumber : -1;
            foreach (var slot in Slots(profile))
            {
                // A missed reading now and then; never inside an episode, which must cross its rule.
                if (!inEpisode && random.Bool(0.08f))
                {
                    continue;
                }

                var at = FixedCaseload.At(day, slot.Hour, random.Number(0, 14));
                foreach (var sign in slot.Signs)
                {
                    var value = Value(random, sign, baseline, inEpisode ? episode!.Kind : null, episodeDay);
                    readings.Add(new DemoReading(caseId, sign.Code, sign.Round(value), sign.Unit, at, slot.Source));
                }
            }
        }

        return readings;
    }

    /// <summary>
    /// One value: the baseline with a device's noise, bounded so that no baseline reading crosses a rule (a weight's noise
    /// is at most 0.3 kg, so no two baseline weights differ by 2 kg), or, inside an episode, a value across the rule.
    /// </summary>
    private static decimal Value(Randomizer random, VitalSign sign, Baseline baseline, EpisodeKind? episode, int episodeDay)
    {
        return (sign.Code, episode) switch
        {
            // Up 0.4 kg the first day and 2.8 kg the second: more than 2 kg within 48 hours of the first day's reading
            // whatever the noise, even when the day before was missed or is the day of discharge.
            ("29463-7", EpisodeKind.WeightGain) => baseline.Weight + (episodeDay == 0 ? 0.4m : 2.8m) + Noise(random, 0.1m),
            ("29463-7", _) => baseline.Weight + Noise(random, 0.3m),
            ("8480-6", EpisodeKind.HighSystolic) => random.Decimal(146m, 158m),
            ("8480-6", _) => Math.Min(baseline.Systolic + Noise(random, 6m), 136m),
            ("8462-4", _) => Math.Min(baseline.Diastolic + Noise(random, 4m), 86m),
            ("8867-4", _) => Math.Clamp(baseline.HeartRate + Noise(random, 5m), 56m, 110m),
            ("59408-5", EpisodeKind.LowOxygen) => random.Number(91, 93),
            ("59408-5", _) => Math.Clamp(baseline.Oxygen + random.Number(-1, 1), 94m, 99m),
            ("2339-0", EpisodeKind.HighGlucose) => random.Decimal(315m, 345m),
            ("2339-0", EpisodeKind.LowGlucose) => random.Decimal(58m, 66m),
            ("2339-0", _) => Math.Clamp(baseline.Glucose + Noise(random, 25m), 85m, 240m),
            ("8310-5", EpisodeKind.Fever) => random.Decimal(38.7m, 39.2m),
            ("8310-5", _) => Math.Min(baseline.Temperature + Noise(random, 0.3m), 37.6m),
            _ => throw new InvalidOperationException($"No value for {sign.Code}."),
        };
    }

    private static decimal Noise(Randomizer random, decimal amplitude) => random.Decimal(-amplitude, amplitude);

    /// <summary>When a profile's readings are taken, and from which source.</summary>
    private static Slot[] Slots(Profile profile) => profile switch
    {
        Profile.HeartFailure =>
        [
            new(7, "device", [VitalSign.BodyWeight, VitalSign.SystolicBloodPressure, VitalSign.DiastolicBloodPressure, VitalSign.HeartRate]),
            new(19, "device", [VitalSign.SystolicBloodPressure, VitalSign.DiastolicBloodPressure, VitalSign.HeartRate]),
        ],
        Profile.Copd =>
        [
            new(8, "device", [VitalSign.OxygenSaturation, VitalSign.HeartRate]),
            new(20, "device", [VitalSign.OxygenSaturation, VitalSign.HeartRate]),
        ],
        Profile.PostSurgical =>
        [
            new(8, "device", [VitalSign.BodyTemperature, VitalSign.HeartRate]),
            new(20, "device", [VitalSign.BodyTemperature]),
        ],
        Profile.Diabetes =>
        [
            new(7, "manual", [VitalSign.BloodGlucose]),
            new(12, "manual", [VitalSign.BloodGlucose]),
            new(18, "manual", [VitalSign.BloodGlucose]),
        ],
        Profile.Cardiac => [new(8, "device", [VitalSign.SystolicBloodPressure, VitalSign.DiastolicBloodPressure, VitalSign.HeartRate])],
        _ => [new(9, "device", [VitalSign.BodyTemperature, VitalSign.OxygenSaturation])],
    };

    /// <summary>Which readings a diagnosis calls for.</summary>
    private enum Profile
    {
        HeartFailure,
        Copd,
        PostSurgical,
        Diabetes,
        Cardiac,
        Infection,
    }

    /// <summary>What an episode does to the readings.</summary>
    private enum EpisodeKind
    {
        WeightGain,
        HighSystolic,
        LowOxygen,
        Fever,
        HighGlucose,
        LowGlucose,
    }

    private sealed record Diagnosis(string Code, Profile Profile, int Weight);

    private sealed record Slot(int Hour, string Source, VitalSign[] Signs);

    private sealed record Baseline(decimal Weight, decimal Systolic, decimal Diastolic, decimal HeartRate, decimal Oxygen, decimal Glucose, decimal Temperature);

    private sealed record PlannedEpisode(EpisodeKind Kind, DemoEpisode Episode);
}
