using CareBridge.CareGapEngine.Data;
using CareBridge.CareGapEngine.Entities;
using CareBridge.CareGapEngine.Services;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Infrastructure.Eventing;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.Logging;

namespace CareBridge.CareGapEngine.Handlers;

// Authorization: System-initiated — processes ObservationReceived events under service identity.
// PHI: Evaluates patient vital sign values against clinical thresholds.
// Audit: AlertRaised event records automated clinical alert creation for compliance tracing.
// Log Hygiene: Observation values, alert titles and descriptions are never logged (#42); ids, types and severities only.
public partial class ObservationReceivedHandler : IEventHandler<ObservationReceived>
{
    private readonly CareGapDbContext _db;
    private readonly IEventPublisher _publisher;
    private readonly DomainMetrics _metrics;
    private readonly ILogger<ObservationReceivedHandler> _logger;

    public ObservationReceivedHandler(CareGapDbContext db, IEventPublisher publisher, DomainMetrics metrics, ILogger<ObservationReceivedHandler> logger)
    {
        _db = db;
        _publisher = publisher;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task HandleAsync(ObservationReceived @event, CancellationToken ct = default)
    {
        var alertInfo = ThresholdEvaluator.Evaluate(@event.Type, @event.Value);

        if (alertInfo is null)
        {
            LogWithinNormalRange(_logger, @event.ObservationId, @event.Type);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var alert = new Alert
        {
            Id = Guid.NewGuid(),
            CaseId = @event.CaseId,
            Type = AlertType.AbnormalReading,
            Severity = alertInfo.Severity,
            Title = alertInfo.Title,
            Description = alertInfo.Description,
            SourceEventId = @event.ObservationId,
            Status = AlertStatus.Open,
            CreatedAt = now
        };

        _db.Alerts.Add(alert);
        await _db.SaveChangesAsync(ct);
        _metrics.AlertRaised(alert.Severity, alert.Type);

        LogAlertCreated(_logger, alert.Id, alert.CaseId, alert.Severity, alert.Type);

        try
        {
            await _publisher.PublishAsync(new AlertRaised
            {
                AlertId = alert.Id,
                CaseId = alert.CaseId,
                AlertType = alert.Type,
                Severity = alert.Severity,
                Title = alert.Title,
                Description = alert.Description,
                SourceEventId = alert.SourceEventId,
                CreatedAt = alert.CreatedAt
            }, ct);
        }
        catch (Exception ex)
        {
            LogAlertRaisedPublishFailed(_logger, ex, alert.Id);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Observation {ObservationId} of type {ObservationType} is within normal range, no alert created.")]
    private static partial void LogWithinNormalRange(ILogger logger, Guid observationId, ObservationType observationType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert {AlertId} created for case {CaseId}: severity {Severity}, type {AlertType}")]
    private static partial void LogAlertCreated(ILogger logger, Guid alertId, Guid caseId, Severity severity, AlertType alertType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish AlertRaised event for alert {AlertId}.")]
    private static partial void LogAlertRaisedPublishFailed(ILogger logger, Exception exception, Guid alertId);
}
