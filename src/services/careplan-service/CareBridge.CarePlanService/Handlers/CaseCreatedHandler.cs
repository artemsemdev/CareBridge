using CareBridge.CarePlanService.Data;
using CareBridge.CarePlanService.Entities;
using CareBridge.CarePlanService.Templates;
using CareBridge.Shared.Contracts.Enums;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Infrastructure.Eventing;
using Microsoft.EntityFrameworkCore;

namespace CareBridge.CarePlanService.Handlers;

// Authorization: System-initiated — no user context. Runs under service identity.
// Audit: CarePlanActivated event records automatic care plan creation for audit trail.
// HIPAA Minimum Necessary: Handler receives CaseCreated event with diagnosis code
// (needed for template selection) but does not store patient name or contact info.
public partial class CaseCreatedHandler : IEventHandler<CaseCreated>
{
    private readonly CarePlanDbContext _db;
    private readonly IEventPublisher _publisher;
    private readonly ILogger<CaseCreatedHandler> _logger;

    public CaseCreatedHandler(CarePlanDbContext db, IEventPublisher publisher, ILogger<CaseCreatedHandler> logger)
    {
        _db = db;
        _publisher = publisher;
        _logger = logger;
    }

    public async Task HandleAsync(CaseCreated @event, CancellationToken ct = default)
    {
        var exists = await _db.CarePlans.AnyAsync(p => p.CaseId == @event.CaseId, ct);
        if (exists)
        {
            LogCarePlanExists(_logger, @event.CaseId);
            return;
        }

        var template = CarePlanTemplates.Resolve(@event.DiagnosisCode);
        var activatedAt = DateTimeOffset.UtcNow;

        var plan = new CarePlanEntity
        {
            Id = Guid.NewGuid(),
            CaseId = @event.CaseId,
            TemplateName = template.Name,
            Status = CarePlanStatus.Active,
            ActivatedAt = activatedAt,
            Milestones = template.MilestoneDefinitions.Select(def => new MilestoneEntity
            {
                Id = Guid.NewGuid(),
                Name = def.Name,
                Description = def.Description,
                DueWithinHours = def.DueWithinHours,
                DueAt = activatedAt.AddHours(def.DueWithinHours),
                Status = MilestoneStatus.Pending
            }).ToList()
        };

        _db.CarePlans.Add(plan);
        await _db.SaveChangesAsync(ct);

        LogCarePlanActivated(_logger, plan.Id, plan.CaseId, plan.Milestones.Count);

        try
        {
            await _publisher.PublishAsync(new CarePlanActivated
            {
                CarePlanId = plan.Id,
                CaseId = plan.CaseId,
                TemplateName = plan.TemplateName,
                MilestoneCount = plan.Milestones.Count,
                ActivatedAt = plan.ActivatedAt
            }, ct);
        }
        catch (Exception ex)
        {
            LogCarePlanActivatedPublishFailed(_logger, ex, plan.Id);
        }
    }

    // Log Hygiene: ids and counts only; the event's patient name and diagnosis are never logged (#42).
    [LoggerMessage(Level = LogLevel.Information, Message = "Care plan already exists for case {CaseId}, skipping.")]
    private static partial void LogCarePlanExists(ILogger logger, Guid caseId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Activated care plan {PlanId} for case {CaseId} with {Count} milestones.")]
    private static partial void LogCarePlanActivated(ILogger logger, Guid planId, Guid caseId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish CarePlanActivated event for plan {PlanId}.")]
    private static partial void LogCarePlanActivatedPublishFailed(ILogger logger, Exception exception, Guid planId);
}
