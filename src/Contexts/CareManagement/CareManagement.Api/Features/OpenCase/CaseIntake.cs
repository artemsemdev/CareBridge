using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Policies;
using CareManagement.Domain.Templates;

namespace CareManagement.Api.Features.OpenCase;

/// <summary>
/// The domain steps of intake, without I/O: open the case, select the care-plan template for its primary diagnosis from
/// the <see cref="CarePlanTemplateCatalog"/> (longest diagnosis prefix, else <c>general</c>), instantiate it from the
/// discharge date, create the plan as a draft and activate it through <see cref="CaseLifecyclePolicy.ActivateCarePlan"/>, which moves the case from
/// Open to Active. The caller saves both aggregates in one transaction. The API's <see cref="OpenCaseHandler"/> and the
/// migrator's demo seeder both use it, so seeded cases are opened exactly as real ones.
/// </summary>
internal static class CaseIntake
{
    /// <summary>Runs the intake steps.</summary>
    /// <param name="patientRef">The patient reference.</param>
    /// <param name="primaryDiagnosis">The primary diagnosis.</param>
    /// <param name="dischargeDate">The discharge date.</param>
    /// <param name="templates">The care-plan template catalog.</param>
    /// <param name="now">The current time.</param>
    /// <param name="caseId">
    /// A fixed case id: the demo seeder's caseload (docs/developer/demo-data.md), or the id an API client chose (the
    /// synthetic data generator, #99); <see langword="null"/> generates one.
    /// </param>
    /// <returns>The Active case and its Active plan, or the <see cref="DomainError"/> that refused them.</returns>
    public static Result<OpenedCase> Open(
        PatientRef patientRef,
        DiagnosisCode primaryDiagnosis,
        DischargeDate dischargeDate,
        CarePlanTemplateCatalog templates,
        DateTimeOffset now,
        Guid? caseId = null)
    {
        ArgumentNullException.ThrowIfNull(templates);

        var @case = caseId is { } id
            ? Case.Open(id, patientRef, primaryDiagnosis, dischargeDate, now)
            : Case.Open(patientRef, primaryDiagnosis, dischargeDate, now);

        var instance = templates.SelectFor(primaryDiagnosis).Instantiate(dischargeDate);
        if (instance.Value is not CarePlanTemplateInstance template)
        {
            return instance.Error!;
        }

        var draft = template.CreateDraft(@case.Id, now);
        if (draft.Value is not CarePlan plan)
        {
            return draft.Error!;
        }

        return CaseLifecyclePolicy.ActivateCarePlan(@case, plan, now) switch
        {
            Transition<CarePlanStatus> => new OpenedCase(@case, plan),
            DomainError error => error,
        };
    }
}

/// <summary>A case opened at intake and its activated care plan, not yet saved.</summary>
/// <param name="Case">The case, Active.</param>
/// <param name="CarePlan">The plan, Active.</param>
internal sealed record OpenedCase(Case Case, CarePlan CarePlan);
