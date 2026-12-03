using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareManagement.Domain.Common;
using DomainReason = CareManagement.Domain.Common.Reason;

namespace CareManagement.Api.Features.SkipMilestone;

/// <summary>The request body of <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip</c>.</summary>
/// <param name="Reason">Why the milestone does not apply.</param>
internal sealed record SkipMilestoneRequest(
    [property: Description("Why the milestone does not apply to this patient: 1 to 500 characters. Stored with the milestone, never put in an event.")]
    string? Reason) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The domain's own rule (Reason.Create): required, trimmed, at most 500 characters.
        if (DomainReason.Create(Reason).Error is DomainError.ValidationFailed reason)
        {
            yield return new ValidationResult(reason.Problem, [nameof(Reason)]);
        }
    }
}
