using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using DomainReason = CareManagement.Domain.Common.Reason;

namespace CareManagement.Api.Features.TransitionCase;

/// <summary>
/// The rules that tie the fields to the action: <c>putOnHold</c> needs a valid reason (<see cref="DomainReason.Create"/>),
/// <c>close</c> needs a known outcome, and no action takes a field it does not use. Failures are field errors of a
/// <c>400</c> validation problem.
/// </summary>
internal sealed partial record TransitionCaseRequest : IValidatableObject
{
    /// <summary>The outcome names the request accepts: the JSON names of <see cref="CaseOutcome"/>.</summary>
    public static readonly IReadOnlyDictionary<string, CaseOutcome> OutcomeNames =
        Enum.GetValues<CaseOutcome>().ToDictionary(outcome => JsonNamingPolicy.CamelCase.ConvertName(outcome.ToString()), StringComparer.Ordinal);

    /// <summary>Gets the outcome, once the request is valid.</summary>
    [JsonIgnore]
    public CaseOutcome? ParsedOutcome => Outcome is not null && OutcomeNames.TryGetValue(Outcome, out var outcome) ? outcome : null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Runs only after [Required] and [AllowedValues] passed, so Action is one of the four actions.
        if (Action == PutOnHold)
        {
            if (DomainReason.Create(Reason).Error is DomainError.ValidationFailed reason)
            {
                yield return new ValidationResult(reason.Problem, [nameof(Reason)]);
            }
        }
        else if (Reason is not null)
        {
            yield return new ValidationResult($"A reason is accepted only for {PutOnHold}.", [nameof(Reason)]);
        }

        if (Action == Close)
        {
            if (Outcome is null)
            {
                yield return new ValidationResult($"Closing a case needs an outcome: {string.Join(", ", OutcomeNames.Keys)}.", [nameof(Outcome)]);
            }
            else if (!OutcomeNames.ContainsKey(Outcome))
            {
                yield return new ValidationResult($"An outcome is one of: {string.Join(", ", OutcomeNames.Keys)}.", [nameof(Outcome)]);
            }
        }
        else if (Outcome is not null)
        {
            yield return new ValidationResult($"An outcome is accepted only for {Close}.", [nameof(Outcome)]);
        }
    }
}
