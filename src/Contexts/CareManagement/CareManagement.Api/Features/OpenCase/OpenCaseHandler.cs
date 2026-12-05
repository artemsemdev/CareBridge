using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Templates;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.OpenCase;

/// <summary>
/// Intake: runs <see cref="CaseIntake"/> and saves the case, its plan and the plan's milestones in one transaction through
/// <see cref="IUnitOfWork"/>, so a case is never stored without its active plan. The plan is activated in the same
/// command, with no event hop (#63). The integration events <c>case-opened</c>, <c>case-status-changed</c> and
/// <c>care-plan-activated</c> join the same transaction through the outbox (#65).
/// </summary>
internal sealed class OpenCaseHandler(
    CareManagementDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CarePlanTemplateCatalog templates,
    CareManagementMetrics metrics,
    TimeProvider timeProvider)
{
    public async Task<Result<CaseRepresentation>> HandleAsync(OpenCaseRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = CareManagementTelemetry.ActivitySource.StartActivity("OpenCase");
        var now = timeProvider.GetUtcNow();

        // The validator already checked every field with the same factories; these only turn them into value objects.
        var patient = PatientRef.Create(request.PatientRef);
        if (patient.Value is not PatientRef patientRef)
        {
            return patient.Error!;
        }

        var primaryDiagnosis = DiagnosisCode.Create(request.PrimaryDiagnosis);
        if (primaryDiagnosis.Value is not DiagnosisCode diagnosis)
        {
            return primaryDiagnosis.Error!;
        }

        var discharge = DischargeDate.Create(request.DischargeDate.GetValueOrDefault(), now);
        if (discharge.Value is not DischargeDate dischargeDate)
        {
            return discharge.Error!;
        }

        // A client-chosen id (the synthetic data generator's fixed demo ids, #99) must be free.
        if (request.Id is { } id && await db.Cases.AnyAsync(existing => existing.Id == id, cancellationToken))
        {
            return new DomainError.RuleViolated("case.id-taken", $"A case with the id {id} exists already.");
        }

        var intake = CaseIntake.Open(patientRef, diagnosis, dischargeDate, templates, now, request.Id);
        if (intake.Value is not OpenedCase opened)
        {
            return intake.Error!;
        }

        activity?.SetTag(CareManagementTelemetry.CaseIdAttribute, opened.Case.Id);
        activity?.SetTag(CareManagementTelemetry.CarePlanTemplateAttribute, opened.CarePlan.Template.ToString());

        db.Cases.Add(opened.Case);
        db.CarePlans.Add(opened.CarePlan);

        // case-opened, case-status-changed (Open to Active) and care-plan-activated join the same transaction through the
        // outbox: committed with the case and its plan, or not at all.
        await events.PublishAllAsync(
            IntegrationEventMapper.Map([.. opened.Case.DequeueDomainEvents(), .. opened.CarePlan.DequeueDomainEvents()], opened.CarePlan),
            cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.CaseOpened();
        return CaseRepresentation.From(opened.Case, opened.CarePlan, db.VersionOf(opened.Case));
    }
}
