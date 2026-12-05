using System.ComponentModel.DataAnnotations;
using CareManagement.Domain.Common;
using Microsoft.Extensions.DependencyInjection;
using DomainDiagnosisCode = CareManagement.Domain.Cases.DiagnosisCode;
using DomainDischargeDate = CareManagement.Domain.Cases.DischargeDate;
using DomainPatientRef = CareManagement.Domain.Cases.PatientRef;

namespace CareManagement.Api.Features.OpenCase;

/// <summary>
/// The intake rules beyond <c>[Required]</c>: each field must be a valid domain value. The rules are the domain's own
/// factories (<see cref="DomainPatientRef.Create"/>, <see cref="DomainDiagnosisCode.Create"/>,
/// <see cref="DomainDischargeDate.Create"/>), so the API and the domain cannot disagree; their problems become field
/// errors of a <c>400</c> validation problem, keyed by the request's JSON names. The discharge date is checked against
/// the host's <see cref="TimeProvider"/>.
/// </summary>
internal sealed partial record OpenCaseRequest : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);

        // Runs only after [Required] passed, so no field is null here.
        if (DomainPatientRef.Create(PatientRef).Error is DomainError.ValidationFailed patientRef)
        {
            yield return new ValidationResult(patientRef.Problem, [nameof(PatientRef)]);
        }

        if (DomainDiagnosisCode.Create(PrimaryDiagnosis).Error is DomainError.ValidationFailed diagnosis)
        {
            yield return new ValidationResult(diagnosis.Problem, [nameof(PrimaryDiagnosis)]);
        }

        var now = (validationContext.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        if (DischargeDate is { } dischargeDate
            && DomainDischargeDate.Create(dischargeDate, now).Error is DomainError.ValidationFailed discharge)
        {
            yield return new ValidationResult(discharge.Problem, [nameof(DischargeDate)]);
        }

        if (Id == Guid.Empty)
        {
            yield return new ValidationResult("The id must not be the empty GUID; omit it for a generated one.", [nameof(Id)]);
        }
    }
}
