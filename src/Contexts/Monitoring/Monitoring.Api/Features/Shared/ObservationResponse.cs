using System.ComponentModel;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.Shared;

/// <summary>An observation as the API returns it: from <c>POST</c>, the batch, the case's list and <c>GET</c> by id.</summary>
/// <param name="Id">The observation id.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="Code">The LOINC code of what was measured.</param>
/// <param name="Display">The name of the code.</param>
/// <param name="Value">The value, without trailing zeros.</param>
/// <param name="Unit">The UCUM unit of the value.</param>
/// <param name="EffectiveAt">When the reading was taken, in UTC.</param>
/// <param name="Source">Where it came from.</param>
/// <param name="RecordedAt">When monitoring recorded it, in UTC.</param>
internal sealed record ObservationResponse(
    Guid Id,
    Guid CaseId,
    [property: Description("The LOINC code of what was measured, for example 8867-4 (heart rate).")]
    string Code,
    [property: Description("The name of the code, for display.")]
    string Display,
    [property: Description("The value, in unit, with at most 2 decimal places.")]
    decimal Value,
    [property: Description("The UCUM unit of the value, for example /min, mm[Hg], %, kg, mg/dL or Cel.")]
    string Unit,
    [property: Description("When the reading was taken, in UTC.")]
    DateTimeOffset EffectiveAt,
    [property: Description("manual for an entry by a coordinator or clinician, device for a reading from a device feed.")]
    ObservationSource Source,
    [property: Description("When monitoring recorded the reading, in UTC.")]
    DateTimeOffset RecordedAt)
{
    /// <summary>
    /// A divisor that leaves a decimal's value unchanged and drops its trailing zeros: decimal division returns the
    /// smallest scale that holds the exact quotient.
    /// </summary>
    private const decimal TrailingZeros = 1.000000000000000000000000000000000m;

    /// <summary>Maps an observation to its representation.</summary>
    /// <param name="observation">The observation.</param>
    /// <returns>The representation.</returns>
    public static ObservationResponse From(Observation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);

        // PostgreSQL returns numeric(6,2) with its scale (72.00); the request may have had none (72). Without trailing
        // zeros, the response of POST and every later read write the same JSON number.
        return new ObservationResponse(
            observation.Id,
            observation.CaseId,
            observation.Type.Code,
            observation.Type.Display,
            observation.Value / TrailingZeros,
            observation.Unit,
            observation.EffectiveAt,
            observation.Source,
            observation.RecordedAt);
    }
}
