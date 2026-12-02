using System.Text.Json;
using CareBridge.CarePlanService.Data;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Infrastructure.Eventing;
using Microsoft.EntityFrameworkCore;

namespace CareBridge.CarePlanService.Handlers;

// Authorization: System-initiated — processes TaskCompleted events under service identity.
// Audit: MilestoneCompleted event records automated milestone completion for compliance tracing.
public partial class TaskCompletedHandler : IEventHandler<TaskCompleted>
{
    private readonly CarePlanDbContext _db;
    private readonly IEventPublisher _publisher;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<TaskCompletedHandler> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public TaskCompletedHandler(CarePlanDbContext db, IEventPublisher publisher, IHttpClientFactory httpClientFactory, ILogger<TaskCompletedHandler> logger)
    {
        _db = db;
        _publisher = publisher;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task HandleAsync(TaskCompleted @event, CancellationToken ct = default)
    {
        if (@event.AlertId is null)
        {
            LogManualTask(_logger, @event.TaskId);
            return;
        }

        // Look up the alert from CareGap Engine to determine type and SourceEventId
        var client = _httpClientFactory.CreateClient("CareGapEngine");
        AlertDto? alert;
        try
        {
            var response = await client.GetAsync($"/api/v1/alerts/{@event.AlertId}", ct);
            if (!response.IsSuccessStatusCode)
            {
                LogAlertLookupFailed(_logger, @event.AlertId, response.StatusCode);
                return;
            }
            alert = await JsonSerializer.DeserializeAsync<AlertDto>(
                await response.Content.ReadAsStreamAsync(ct), JsonOptions, ct);
        }
        catch (Exception ex)
        {
            LogAlertLookupError(_logger, ex, @event.AlertId);
            return;
        }

        if (alert is null || alert.Type != "MissedMilestone" || alert.SourceEventId is null)
        {
            LogNotMissedMilestoneAlert(_logger, @event.AlertId);
            return;
        }

        var milestoneId = alert.SourceEventId.Value;

        var milestone = await _db.Milestones
            .Include(m => m.CarePlan)
            .ThenInclude(p => p.Milestones)
            .FirstOrDefaultAsync(m => m.Id == milestoneId, ct);

        if (milestone is null)
        {
            LogMilestoneNotFound(_logger, milestoneId);
            return;
        }

        if (milestone.Status is MilestoneStatus.Completed or MilestoneStatus.Skipped)
        {
            LogMilestoneAlreadyClosed(_logger, milestoneId, milestone.Status);
            return;
        }

        milestone.Status = MilestoneStatus.Completed;
        milestone.CompletedAt = DateTimeOffset.UtcNow;

        var plan = milestone.CarePlan;
        if (plan.Milestones.All(m => m.Status is MilestoneStatus.Completed or MilestoneStatus.Skipped))
        {
            plan.Status = CarePlanStatus.Completed;
            plan.CompletedAt = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(ct);

        LogMilestoneCompleted(_logger, milestoneId, @event.TaskId);

        try
        {
            await _publisher.PublishAsync(new MilestoneCompleted
            {
                MilestoneId = milestone.Id,
                CarePlanId = plan.Id,
                CaseId = plan.CaseId,
                MilestoneName = milestone.Name,
                CompletedAt = milestone.CompletedAt!.Value
            }, ct);
        }
        catch (Exception ex)
        {
            LogMilestoneCompletedPublishFailed(_logger, ex, milestone.Id);
        }
    }

    private sealed record AlertDto(Guid Id, Guid CaseId, string Type, string Severity, string Title, string Description, Guid? SourceEventId, string Status);

    // Log Hygiene: ids, statuses and HTTP status codes only (#42).
    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} has no AlertId (manual task), skipping milestone completion.")]
    private static partial void LogManualTask(ILogger logger, Guid taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not look up alert {AlertId} — HTTP {StatusCode}.")]
    private static partial void LogAlertLookupFailed(ILogger logger, Guid? alertId, System.Net.HttpStatusCode statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to look up alert {AlertId} from CareGap Engine.")]
    private static partial void LogAlertLookupError(ILogger logger, Exception exception, Guid? alertId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert {AlertId} is not a MissedMilestone alert, skipping.")]
    private static partial void LogNotMissedMilestoneAlert(ILogger logger, Guid? alertId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Milestone {MilestoneId} not found.")]
    private static partial void LogMilestoneNotFound(ILogger logger, Guid milestoneId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Milestone {MilestoneId} already in status {Status}, skipping.")]
    private static partial void LogMilestoneAlreadyClosed(ILogger logger, Guid milestoneId, MilestoneStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Milestone {MilestoneId} completed via task {TaskId}.")]
    private static partial void LogMilestoneCompleted(ILogger logger, Guid milestoneId, Guid taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish MilestoneCompleted event for milestone {MilestoneId}.")]
    private static partial void LogMilestoneCompletedPublishFailed(ILogger logger, Exception exception, Guid milestoneId);
}
