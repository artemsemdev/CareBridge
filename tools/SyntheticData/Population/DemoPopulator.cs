using System.Diagnostics;
using System.Net;
using CareBridge.SyntheticData.Api;
using CareBridge.SyntheticData.Dataset;
using CareBridge.SyntheticData.Reset;
using Microsoft.Extensions.Options;

namespace CareBridge.SyntheticData.Population;

/// <summary>
/// Populates an environment with the demo dataset through the context APIs, as a coordinator and a clinician would, so
/// every integration event, alert, task, audit record and insights projection is the real one:
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><description>empties the context databases (<see cref="DemoDatabaseReset"/>) unless <c>Reset</c> is off;</description></item>
/// <item><description>opens every case with its fixed id and back-dated discharge date;</description></item>
/// <item><description>completes and skips the milestones the dataset says;</description></item>
/// <item><description>records the readings, back-dated, in batches that keep each case's readings together;</description></item>
/// <item><description>waits for the alerts the episodes raise, acknowledges or resolves them, and assigns or completes the tasks coordination creates from them;</description></item>
/// <item><description>creates the manual tasks, proposes and books the appointments;</description></item>
/// <item><description>puts cases on hold, marks them readmitted or closes them, last, because both cancel the plan;</description></item>
/// <item><description>records the run for the demo banner (<see cref="DemoRunLog"/>).</description></item>
/// </list>
/// Only discharge dates and reading times can be back-dated; everything else happens now (docs/developer/demo-data.md,
/// "Back-dating").
/// </remarks>
internal sealed partial class DemoPopulator(
    IOptions<SyntheticDataOptions> options,
    DemoDatabaseReset reset,
    DemoRunLog runLog,
    CareManagementClient careManagement,
    MonitoringClient monitoring,
    CoordinationClient coordination,
    TimeProvider timeProvider,
    ILogger<DemoPopulator> logger)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Runs the whole population.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What was populated.</returns>
    public async Task<PopulationSummary> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var stopwatch = Stopwatch.StartNew();

        if (settings.Reset)
        {
            await reset.ResetAsync(cancellationToken);
            LogStep(logger, "reset", stopwatch.Elapsed);
        }

        var dataset = DemoDatasetGenerator.Generate(settings.Seed, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime), settings.GeneratedPatients);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelism, CancellationToken = cancellationToken };
        var warnings = 0;

        await Parallel.ForEachAsync(dataset.Patients, parallel, async (patient, token) =>
        {
            try
            {
                await careManagement.OpenCaseAsync(patient, token);
            }
            catch (ApiException exception) when (exception.Status == HttpStatusCode.Conflict)
            {
                throw new InvalidOperationException(
                    $"Case {patient.CaseId} ({patient.PatientRef}) exists already. Run with SyntheticData:Reset=true, the default, to empty the databases first.",
                    exception);
            }
        });
        LogStep(logger, "cases", stopwatch.Elapsed);

        await Parallel.ForEachAsync(dataset.Patients.Where(patient => patient.Milestones.Any(m => m.Plan != MilestonePlan.LeaveOpen)), parallel, async (patient, token) =>
            Interlocked.Add(ref warnings, await ResolveMilestonesAsync(patient, token)));
        LogStep(logger, "milestones", stopwatch.Elapsed);

        await Parallel.ForEachAsync(Batches(dataset.Patients), parallel, async (batch, token) => await monitoring.RecordBatchAsync(batch, token));
        LogStep(logger, "readings", stopwatch.Elapsed);

        warnings += await TriageAsync(dataset, settings, parallel, cancellationToken);
        LogStep(logger, "alerts", stopwatch.Elapsed);

        await Parallel.ForEachAsync(dataset.Patients, parallel, async (patient, token) =>
        {
            foreach (var task in patient.Tasks)
            {
                var created = await coordination.CreateTaskAsync(patient.CaseId, task, token);
                await ApplyTaskPlanAsync(created, task.Plan, settings.CoordinatorSubject, token);
            }

            if (patient.Appointments.Count > 0)
            {
                var plan = patient.Appointments.Any(appointment => appointment.MilestoneCode is not null)
                    ? (await careManagement.GetCarePlanAsync(patient.CaseId, token)).Value
                    : null;
                foreach (var appointment in patient.Appointments)
                {
                    var milestoneId = plan?.Milestones.FirstOrDefault(milestone => milestone.Code == appointment.MilestoneCode)?.Id;
                    await coordination.ProposeAndBookAsync(patient.CaseId, appointment, milestoneId, token);
                }
            }
        });
        LogStep(logger, "tasks and appointments", stopwatch.Elapsed);

        await Parallel.ForEachAsync(dataset.Patients.Where(patient => patient.Outcome.Status != CaseEnd.Active), parallel, async (patient, token) =>
        {
            var current = await careManagement.GetCaseAsync(patient.CaseId, token);
            var (action, reason, outcome) = patient.Outcome.Status switch
            {
                CaseEnd.OnHold => ("putOnHold", patient.Outcome.HoldReason, (string?)null),
                CaseEnd.Readmitted => ("markReadmitted", null, null),
                _ => ("close", null, patient.Outcome.ClosedOutcome),
            };
            await careManagement.TransitionAsync(patient.CaseId, action, reason, outcome, current.EntityTag!, token);
        });
        LogStep(logger, "case transitions", stopwatch.Elapsed);

        var completedAt = timeProvider.GetUtcNow();
        await runLog.RecordAsync(dataset.Seed, completedAt, cancellationToken);

        var summary = new PopulationSummary(
            dataset.Seed,
            dataset.Patients.Count,
            dataset.Patients.Sum(patient => patient.Readings.Count),
            dataset.Patients.Sum(patient => patient.Episodes.Count),
            dataset.Patients.Sum(patient => patient.Tasks.Count),
            dataset.Patients.Sum(patient => patient.Appointments.Count),
            warnings,
            stopwatch.Elapsed);
        LogDone(logger, summary.Cases, summary.Readings, summary.Episodes, summary.Tasks, summary.Appointments, summary.Warnings, summary.Elapsed);
        return summary;
    }

    /// <summary>
    /// Packs the readings into batches of at most <see cref="MonitoringClient.MaxBatchSize"/>, each case's readings in one
    /// batch, in time order: a trend rule then sees a case's whole history when it evaluates the case's latest readings,
    /// however the batches run in parallel.
    /// </summary>
    /// <param name="patients">The patients.</param>
    /// <returns>The batches.</returns>
    internal static IReadOnlyList<IReadOnlyList<DemoReading>> Batches(IEnumerable<DemoPatient> patients)
    {
        var batches = new List<IReadOnlyList<DemoReading>>();
        var current = new List<DemoReading>();
        foreach (var patient in patients.Where(patient => patient.Readings.Count > 0))
        {
            var readings = patient.Readings.OrderBy(reading => reading.EffectiveAt).ToList();
            if (readings.Count > MonitoringClient.MaxBatchSize)
            {
                throw new InvalidOperationException($"{patient.PatientRef} has {readings.Count} readings, more than one batch holds.");
            }

            if (current.Count + readings.Count > MonitoringClient.MaxBatchSize)
            {
                batches.Add(current);
                current = [];
            }

            current.AddRange(readings);
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        return batches;
    }

    private async Task<int> ResolveMilestonesAsync(DemoPatient patient, CancellationToken cancellationToken)
    {
        var plan = await careManagement.GetCarePlanAsync(patient.CaseId, cancellationToken);
        var tag = plan.EntityTag!;
        var warnings = 0;
        foreach (var milestone in patient.Milestones.Where(milestone => milestone.Plan != MilestonePlan.LeaveOpen))
        {
            var target = plan.Value.Milestones.FirstOrDefault(candidate => candidate.Code == milestone.Code);
            if (target is null || target.Status is not ("pending" or "due"))
            {
                // The scheduler can mark an old milestone missed before the generator gets to it.
                warnings++;
                continue;
            }

            try
            {
                var updated = milestone.Plan == MilestonePlan.Complete
                    ? await careManagement.CompleteMilestoneAsync(patient.CaseId, target.Id, tag, cancellationToken)
                    : await careManagement.SkipMilestoneAsync(patient.CaseId, target.Id, milestone.SkipReason!, tag, cancellationToken);
                tag = updated.EntityTag ?? (await careManagement.GetCarePlanAsync(patient.CaseId, cancellationToken)).EntityTag!;
            }
            catch (ApiException exception) when (exception.Status is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                // Missed in the meantime, or the plan changed under us: skip this one and carry on with a fresh tag.
                LogMilestoneSkipped(logger, milestone.Code, patient.PatientRef, (int)exception.Status!);
                warnings++;
                tag = (await careManagement.GetCarePlanAsync(patient.CaseId, cancellationToken)).EntityTag!;
            }
        }

        return warnings;
    }

    /// <summary>
    /// Waits for the alerts of the episodes, then acknowledges or resolves them and assigns or completes their tasks. An
    /// episode's readings can hit its rule more than once; monitoring folds the repeats into one alert per case and rule.
    /// </summary>
    private async Task<int> TriageAsync(DemoDataset dataset, SyntheticDataOptions settings, ParallelOptions parallel, CancellationToken cancellationToken)
    {
        var episodes = dataset.Patients
            .SelectMany(patient => patient.Episodes.Select(episode => (patient.CaseId, Episode: episode)))
            .ToDictionary(pair => (pair.CaseId, pair.Episode.RuleId), pair => pair.Episode);
        if (episodes.Count == 0)
        {
            return 0;
        }

        var alerts = await WaitForAsync(
            monitoring.ListRuleAlertsAsync,
            found => episodes.Keys.All(key => found.Any(alert => alert.CaseId == key.CaseId && alert.RuleId == key.RuleId)),
            settings.SettleTimeout,
            cancellationToken);
        var planned = alerts
            .Where(alert => alert.RuleId is not null && episodes.ContainsKey((alert.CaseId, alert.RuleId)))
            .Select(alert => (Alert: alert, Episode: episodes[(alert.CaseId, alert.RuleId!)]))
            .ToList();
        var missing = episodes.Count - planned.Select(pair => (pair.Alert.CaseId, pair.Alert.RuleId)).Distinct().Count();
        if (missing > 0)
        {
            LogAlertsMissing(logger, missing, settings.SettleTimeout);
        }

        var handled = planned.Where(pair => pair.Episode.Handling != EpisodeHandling.LeaveOpen).ToList();
        await Parallel.ForEachAsync(handled, parallel, async (pair, token) =>
        {
            if (pair.Episode.Handling == EpisodeHandling.Resolve)
            {
                await monitoring.ResolveAsync(pair.Alert, pair.Episode.ResolutionNote!, token);
            }
            else
            {
                await monitoring.AcknowledgeAsync(pair.Alert, token);
            }
        });

        var alertIds = handled.ToDictionary(pair => pair.Alert.Id, pair => pair.Episode.Handling);
        var tasks = await WaitForAsync(
            coordination.ListAlertTasksAsync,
            found => alertIds.Keys.All(id => found.Any(task => task.AlertId == id)),
            settings.SettleTimeout,
            cancellationToken);
        var followUps = tasks.Where(task => task.AlertId is { } id && alertIds.ContainsKey(id)).ToList();
        await Parallel.ForEachAsync(followUps, parallel, async (task, token) =>
            await ApplyTaskPlanAsync(task, alertIds[task.AlertId!.Value] == EpisodeHandling.Resolve ? TaskPlan.Complete : TaskPlan.Assign, settings.CoordinatorSubject, token));

        return missing + (alertIds.Count - followUps.Select(task => task.AlertId).Distinct().Count());
    }

    private async Task ApplyTaskPlanAsync(TaskBody task, TaskPlan plan, string? coordinator, CancellationToken cancellationToken)
    {
        switch (plan)
        {
            case TaskPlan.Complete:
                await coordination.StartAndCompleteAsync(task, cancellationToken);
                break;
            case TaskPlan.Assign when coordinator is not null:
                await coordination.AssignAsync(task, coordinator, cancellationToken);
                break;
            default:
                break;
        }
    }

    private async Task<IReadOnlyList<T>> WaitForAsync<T>(
        Func<CancellationToken, Task<IReadOnlyList<T>>> list,
        Func<IReadOnlyList<T>, bool> complete,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = timeProvider.GetUtcNow() + timeout;
        while (true)
        {
            var found = await list(cancellationToken);
            if (complete(found) || timeProvider.GetUtcNow() >= deadline)
            {
                return found;
            }

            await Task.Delay(PollInterval, timeProvider, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {Step} done after {Elapsed}.")]
    private static partial void LogStep(ILogger logger, string step, TimeSpan elapsed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Milestone {Code} of {PatientRef} was not completed or skipped: {Status}.")]
    private static partial void LogMilestoneSkipped(ILogger logger, string code, string patientRef, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Missing} planned alerts or their tasks did not appear within {Timeout}; they stay untriaged.")]
    private static partial void LogAlertsMissing(ILogger logger, int missing, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Information, Message = "Populated {Cases} cases, {Readings} readings, {Episodes} alert episodes, {Tasks} manual tasks and {Appointments} appointments with {Warnings} warnings in {Elapsed}.")]
    private static partial void LogDone(ILogger logger, int cases, int readings, int episodes, int tasks, int appointments, int warnings, TimeSpan elapsed);
}

/// <summary>What a run populated.</summary>
/// <param name="Seed">The seed.</param>
/// <param name="Cases">The cases opened.</param>
/// <param name="Readings">The readings recorded.</param>
/// <param name="Episodes">The episodes that raise alerts.</param>
/// <param name="Tasks">The manual tasks created.</param>
/// <param name="Appointments">The appointments booked.</param>
/// <param name="Warnings">Planned steps that did not happen (a milestone missed first, an alert that did not appear in time).</param>
/// <param name="Elapsed">How long it took.</param>
internal sealed record PopulationSummary(int Seed, int Cases, int Readings, int Episodes, int Tasks, int Appointments, int Warnings, TimeSpan Elapsed);
