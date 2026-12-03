using CareManagement.Domain.Common;

namespace CareManagement.Domain.Cases;

/// <summary>
/// The calendar date the patient left the hospital. At intake it must lie between <see cref="MaxAgeInDays"/> days
/// before today and today, where today is the calendar date of <c>now</c> in its own offset (UTC when it comes from
/// <see cref="TimeProvider.GetUtcNow"/>). A discharge in the future has not happened yet, and a case opened more than
/// a year after discharge is no longer post-discharge care.
/// </summary>
public sealed record DischargeDate
{
    /// <summary>The oldest discharge, in days before today, that a new case accepts.</summary>
    public const int MaxAgeInDays = 365;

    private DischargeDate(DateOnly value)
    {
        Value = value;
    }

    /// <summary>Gets the date.</summary>
    public DateOnly Value { get; }

    /// <summary>Creates a discharge date for a new case.</summary>
    /// <param name="value">The discharge date.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The date, or <see cref="DomainError.ValidationFailed"/> when it is in the future or too old.</returns>
    public static Result<DischargeDate> Create(DateOnly value, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.DateTime);
        if (value > today)
        {
            return new DomainError.ValidationFailed("dischargeDate", "The discharge date cannot be in the future.");
        }

        if (value < today.AddDays(-MaxAgeInDays))
        {
            return new DomainError.ValidationFailed(
                "dischargeDate",
                $"The discharge date cannot be more than {MaxAgeInDays} days ago.");
        }

        return new DischargeDate(value);
    }

    /// <summary>Gets the date a number of days after the discharge, for milestone due dates.</summary>
    /// <param name="days">The number of days. Zero is the discharge date itself.</param>
    /// <returns>The date.</returns>
    public DateOnly AddDays(int days) => Value.AddDays(days);

    /// <inheritdoc/>
    public override string ToString() => Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
