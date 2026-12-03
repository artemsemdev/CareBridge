using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.RecordObservation;

/// <summary>
/// One reading to record: the body of <c>POST /api/v1/observations</c> and an item of
/// <c>POST /api/v1/observations:batch</c>. Every field is required here; the code, unit, value and time are checked by the
/// domain's own factories in <see cref="Validate"/>, so the API and the domain cannot disagree.
/// </summary>
/// <param name="CaseId">The case the reading belongs to.</param>
/// <param name="Code">The LOINC code of what was measured.</param>
/// <param name="Value">The value.</param>
/// <param name="Unit">The UCUM unit of the value.</param>
/// <param name="EffectiveAt">When the reading was taken.</param>
/// <param name="Source">Where it came from.</param>
internal sealed partial record RecordObservationRequest(
    [property: Description("The case the reading belongs to.")]
    [Required]
    Guid? CaseId,
    [property: Description(
        "The LOINC code of what was measured: 8867-4 heart rate, 8480-6 systolic and 8462-4 diastolic blood pressure, "
        + "59408-5 oxygen saturation, 29463-7 body weight, 2339-0 blood glucose, 8310-5 body temperature.")]
    [Required]
    string? Code,
    [property: Description("The value, with at most 2 decimal places, within the plausible range of the code.")]
    [Required]
    decimal? Value,
    [property: Description(
        "The UCUM unit of the code, exactly and case-sensitive: /min, mm[Hg], %, kg, mg/dL or Cel. Display units such "
        + "as bpm, mmHg or °C are refused.")]
    [Required]
    string? Unit,
    [property: Description(
        "When the reading was taken, with an offset. At most 5 minutes ahead of the server's clock and at most 365 days "
        + "old. Stored in UTC, to the microsecond.")]
    [Required]
    DateTimeOffset? EffectiveAt,
    [property: Description("manual for an entry by a coordinator or clinician, device for a reading from a device feed.")]
    [Required]
    ObservationSource? Source) : IValidatableObject
{
    /// <summary>
    /// Checks the reading with the domain's factories against the host's <see cref="TimeProvider"/>. Runs only after
    /// <c>[Required]</c> passed. Each problem becomes a field error of a <c>400</c> validation problem, keyed by the JSON
    /// name (<c>items[3].value</c> in a batch); the messages name the rule, never the rejected value.
    /// </summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);

        var now = (validationContext.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System).GetUtcNow();
        return Check(now).Select(error => new ValidationResult(error.Problem, [MemberName(error.Field)]));
    }

    /// <summary>
    /// Turns the request into an observation, recorded at <paramref name="now"/>. Validation already ran, so this fails
    /// only when the clock moved a reading out of its window in between.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The observation, or the first <see cref="DomainError"/> that refused it.</returns>
    public Result<Observation> ToObservation(DateTimeOffset now)
    {
        var code = ObservationType.FromCode(Code);
        if (code.Value is not ObservationType type)
        {
            return code.Error!;
        }

        var reading = Measurement.Create(type, Value.GetValueOrDefault(), Unit);
        if (reading.Value is not Measurement measurement)
        {
            return reading.Error!;
        }

        var effective = EffectiveTime.Create(EffectiveAt.GetValueOrDefault(), now);
        if (effective.Value is not EffectiveTime effectiveAt)
        {
            return effective.Error!;
        }

        return Observation.Record(CaseId.GetValueOrDefault(), measurement, effectiveAt, Source.GetValueOrDefault(), now);
    }

    /// <summary>Every problem of the request, in field order: case, code, unit or value, effective time.</summary>
    private IEnumerable<DomainError.ValidationFailed> Check(DateTimeOffset now)
    {
        if (CaseId == Guid.Empty)
        {
            yield return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        switch (ObservationType.FromCode(Code))
        {
            case DomainError.ValidationFailed code:
                yield return code;
                break;

            // The unit and the value are checked against the type, so only a known code can have their problems.
            case ObservationType type when Measurement.Create(type, Value.GetValueOrDefault(), Unit).Error is DomainError.ValidationFailed measurement:
                yield return measurement;
                break;
        }

        if (EffectiveTime.Create(EffectiveAt.GetValueOrDefault(), now).Error is DomainError.ValidationFailed effectiveAt)
        {
            yield return effectiveAt;
        }
    }

    /// <summary>The C# member of a domain field: the validation pipeline names the error by the member's JSON name.</summary>
    private static string MemberName(string field) => field switch
    {
        "caseId" => nameof(CaseId),
        "code" => nameof(Code),
        "value" => nameof(Value),
        "unit" => nameof(Unit),
        "effectiveAt" => nameof(EffectiveAt),
        _ => field,
    };
}
