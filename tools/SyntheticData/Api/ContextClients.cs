using CareBridge.SyntheticData.Dataset;

namespace CareBridge.SyntheticData.Api;

/// <summary>
/// The care management API (src/Contexts/CareManagement/README.md): intake with the dataset's fixed case id, the care
/// plan, milestone completion and skips, and case transitions. Each command sends the <c>ETag</c> it was given as
/// <c>If-Match</c>.
/// </summary>
/// <param name="httpClient">The typed client.</param>
internal sealed class CareManagementClient(HttpClient httpClient) : ContextApiClient(httpClient)
{
    private const string Cases = "/api/v1/cases";

    /// <summary>Opens the case of a patient with its fixed id.</summary>
    /// <param name="patient">The patient.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The case.</returns>
    public Task<ApiResult<CaseBody>> OpenCaseAsync(DemoPatient patient, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patient);
        return SendAsync<CaseBody>(
            HttpMethod.Post,
            Cases,
            new { id = patient.CaseId, patientRef = patient.PatientRef, primaryDiagnosis = patient.Diagnosis, dischargeDate = patient.DischargeDate },
            ifMatch: null,
            idempotent: true,
            cancellationToken);
    }

    /// <summary>Reads a case and its <c>ETag</c>.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The case.</returns>
    public Task<ApiResult<CaseBody>> GetCaseAsync(Guid caseId, CancellationToken cancellationToken) =>
        SendAsync<CaseBody>(HttpMethod.Get, $"{Cases}/{caseId}", body: null, ifMatch: null, idempotent: false, cancellationToken);

    /// <summary>Reads a case's care plan and its <c>ETag</c>.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The plan.</returns>
    public Task<ApiResult<CarePlanBody>> GetCarePlanAsync(Guid caseId, CancellationToken cancellationToken) =>
        SendAsync<CarePlanBody>(HttpMethod.Get, $"{Cases}/{caseId}/care-plan", body: null, ifMatch: null, idempotent: false, cancellationToken);

    /// <summary>Completes a milestone by hand.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="planTag">The plan's <c>ETag</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The plan.</returns>
    public Task<ApiResult<CarePlanBody>> CompleteMilestoneAsync(Guid caseId, Guid milestoneId, string planTag, CancellationToken cancellationToken) =>
        SendAsync<CarePlanBody>(HttpMethod.Post, $"{Cases}/{caseId}/care-plan/milestones/{milestoneId}:complete", new { source = "manual" }, planTag, idempotent: false, cancellationToken);

    /// <summary>Skips a milestone with a reason.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="reason">Why.</param>
    /// <param name="planTag">The plan's <c>ETag</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The plan.</returns>
    public Task<ApiResult<CarePlanBody>> SkipMilestoneAsync(Guid caseId, Guid milestoneId, string reason, string planTag, CancellationToken cancellationToken) =>
        SendAsync<CarePlanBody>(HttpMethod.Post, $"{Cases}/{caseId}/care-plan/milestones/{milestoneId}:skip", new { reason }, planTag, idempotent: false, cancellationToken);

    /// <summary>Moves a case: <c>putOnHold</c> with a reason, <c>close</c> with an outcome, or <c>markReadmitted</c>.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="action">The action.</param>
    /// <param name="reason">The reason of <c>putOnHold</c>.</param>
    /// <param name="outcome">The outcome of <c>close</c>.</param>
    /// <param name="caseTag">The case's <c>ETag</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The case.</returns>
    public Task<ApiResult<CaseBody>> TransitionAsync(Guid caseId, string action, string? reason, string? outcome, string caseTag, CancellationToken cancellationToken) =>
        SendAsync<CaseBody>(HttpMethod.Post, $"{Cases}/{caseId}:transition", new { action, reason, outcome }, caseTag, idempotent: false, cancellationToken);
}

/// <summary>The fields of a case the generator reads.</summary>
/// <param name="Id">The case id.</param>
/// <param name="Status">The status.</param>
internal sealed record CaseBody(Guid Id, string Status);

/// <summary>The fields of a care plan the generator reads.</summary>
/// <param name="Id">The plan id.</param>
/// <param name="Status">The status.</param>
/// <param name="Milestones">The milestones.</param>
internal sealed record CarePlanBody(Guid Id, string Status, IReadOnlyList<MilestoneBody> Milestones);

/// <summary>The fields of a milestone the generator reads.</summary>
/// <param name="Id">The milestone id.</param>
/// <param name="Code">The template's code.</param>
/// <param name="Status">The status.</param>
internal sealed record MilestoneBody(Guid Id, string Code, string Status);

/// <summary>
/// The monitoring API (src/Contexts/Monitoring/README.md): batch ingest of the readings, the alerts they raise, and
/// alert triage.
/// </summary>
/// <param name="httpClient">The typed client.</param>
internal sealed class MonitoringClient(HttpClient httpClient) : ContextApiClient(httpClient)
{
    /// <summary>The most readings in one batch.</summary>
    public const int MaxBatchSize = 500;

    private const string Alerts = "/api/v1/alerts";

    /// <summary>Records up to <see cref="MaxBatchSize"/> readings, all or nothing.</summary>
    /// <param name="readings">The readings.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task RecordBatchAsync(IReadOnlyList<DemoReading> readings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readings);
        await SendAsync<object>(
            HttpMethod.Post,
            "/api/v1/observations:batch",
            new { items = readings.Select(reading => new { reading.CaseId, reading.Code, reading.Value, reading.Unit, reading.EffectiveAt, reading.Source }).ToArray() },
            ifMatch: null,
            idempotent: true,
            cancellationToken);
    }

    /// <summary>Lists every threshold and trend alert, all pages.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The alerts.</returns>
    public async Task<IReadOnlyList<AlertBody>> ListRuleAlertsAsync(CancellationToken cancellationToken)
    {
        var alerts = new List<AlertBody>();
        string? cursor = null;
        do
        {
            var path = $"{Alerts}?type=threshold&type=trend&pageSize=100" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            var page = (await SendAsync<Page<AlertBody>>(HttpMethod.Get, path, body: null, ifMatch: null, idempotent: false, cancellationToken)).Value;
            alerts.AddRange(page.Items);
            cursor = page.HasMore ? page.NextCursor : null;
        }
        while (cursor is not null);

        return alerts;
    }

    /// <summary>Acknowledges an alert.</summary>
    /// <param name="alert">The alert, with its <c>ETag</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The alert.</returns>
    public async Task<AlertBody> AcknowledgeAsync(AlertBody alert, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return (await SendAsync<AlertBody>(HttpMethod.Post, $"{Alerts}/{alert.Id}:acknowledge", body: null, alert.Etag, idempotent: false, cancellationToken)).Value;
    }

    /// <summary>Resolves an alert with a note.</summary>
    /// <param name="alert">The alert, with its <c>ETag</c>.</param>
    /// <param name="note">The note.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The alert.</returns>
    public async Task<AlertBody> ResolveAsync(AlertBody alert, string note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return (await SendAsync<AlertBody>(HttpMethod.Post, $"{Alerts}/{alert.Id}:resolve", new { note }, alert.Etag, idempotent: false, cancellationToken)).Value;
    }
}

/// <summary>The fields of an alert the generator reads.</summary>
/// <param name="Id">The alert id.</param>
/// <param name="CaseId">The case.</param>
/// <param name="Status">The status.</param>
/// <param name="RuleId">The rule.</param>
/// <param name="Etag">The entity tag.</param>
internal sealed record AlertBody(Guid Id, Guid CaseId, string Status, string? RuleId, string Etag);

/// <summary>
/// The coordination API (src/Contexts/Coordination/README.md): the tasks coordination creates from alerts, manual tasks,
/// and appointments.
/// </summary>
/// <param name="httpClient">The typed client.</param>
internal sealed class CoordinationClient(HttpClient httpClient) : ContextApiClient(httpClient)
{
    private const string Tasks = "/api/v1/tasks";

    private const string Appointments = "/api/v1/appointments";

    /// <summary>Lists every alert follow-up task, all pages.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The tasks.</returns>
    public async Task<IReadOnlyList<TaskBody>> ListAlertTasksAsync(CancellationToken cancellationToken)
    {
        var tasks = new List<TaskBody>();
        string? cursor = null;
        do
        {
            var path = $"{Tasks}?type=alertFollowUp&pageSize=100" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            var page = (await SendAsync<Page<TaskBody>>(HttpMethod.Get, path, body: null, ifMatch: null, idempotent: false, cancellationToken)).Value;
            tasks.AddRange(page.Items);
            cursor = page.HasMore ? page.NextCursor : null;
        }
        while (cursor is not null);

        return tasks;
    }

    /// <summary>Creates a manual task.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="task">The task.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task<TaskBody> CreateTaskAsync(Guid caseId, DemoTask task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        return (await SendAsync<TaskBody>(
            HttpMethod.Post,
            Tasks,
            new { caseId, title = task.Title, description = task.Description, priority = task.Priority },
            ifMatch: null,
            idempotent: true,
            cancellationToken)).Value;
    }

    /// <summary>Assigns a task to a user.</summary>
    /// <param name="task">The task, with its <c>ETag</c>.</param>
    /// <param name="assigneeId">The user's subject.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task<TaskBody> AssignAsync(TaskBody task, string assigneeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        return (await SendAsync<TaskBody>(HttpMethod.Post, $"{Tasks}/{task.Id}:assign", new { assigneeId }, task.Etag, idempotent: false, cancellationToken)).Value;
    }

    /// <summary>Starts a task (assigning an unassigned one to the caller) and completes it.</summary>
    /// <param name="task">The task, with its <c>ETag</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task<TaskBody> StartAndCompleteAsync(TaskBody task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var started = (await SendAsync<TaskBody>(HttpMethod.Post, $"{Tasks}/{task.Id}:start", body: null, task.Etag, idempotent: false, cancellationToken)).Value;
        return (await SendAsync<TaskBody>(HttpMethod.Post, $"{Tasks}/{task.Id}:complete", body: null, started.Etag, idempotent: false, cancellationToken)).Value;
    }

    /// <summary>Proposes an appointment and books it.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="appointment">The appointment.</param>
    /// <param name="milestoneId">The appointment milestone it fulfils, if any.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The appointment.</returns>
    public async Task<AppointmentBody> ProposeAndBookAsync(Guid caseId, DemoAppointment appointment, Guid? milestoneId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        var proposed = (await SendAsync<AppointmentBody>(
            HttpMethod.Post,
            Appointments,
            new
            {
                caseId,
                type = appointment.Type,
                scheduledAt = appointment.ScheduledAt,
                durationMinutes = appointment.DurationMinutes,
                location = appointment.Location,
                milestoneId,
            },
            ifMatch: null,
            idempotent: true,
            cancellationToken)).Value;
        return (await SendAsync<AppointmentBody>(HttpMethod.Post, $"{Appointments}/{proposed.Id}:book", body: null, proposed.Etag, idempotent: false, cancellationToken)).Value;
    }
}

/// <summary>The fields of a task the generator reads.</summary>
/// <param name="Id">The task id.</param>
/// <param name="CaseId">The case.</param>
/// <param name="Status">The status.</param>
/// <param name="AlertId">The alert it follows up.</param>
/// <param name="AssigneeId">The assignee.</param>
/// <param name="Etag">The entity tag.</param>
internal sealed record TaskBody(Guid Id, Guid CaseId, string Status, Guid? AlertId, string? AssigneeId, string Etag);

/// <summary>The fields of an appointment the generator reads.</summary>
/// <param name="Id">The appointment id.</param>
/// <param name="Status">The status.</param>
/// <param name="Etag">The entity tag.</param>
internal sealed record AppointmentBody(Guid Id, string Status, string Etag);
