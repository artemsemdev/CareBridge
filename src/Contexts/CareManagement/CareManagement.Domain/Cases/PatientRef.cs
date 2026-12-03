using System.Text.RegularExpressions;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Cases;

/// <summary>
/// An opaque reference to the patient a case is about: <c>PT-</c> followed by 6 to 10 digits, for example
/// <c>PT-000123</c>. It is a synthetic surrogate (ADR-010), not a medical record number, and it carries no name,
/// date of birth or other PHI. Input is trimmed and upper-cased.
/// </summary>
public sealed partial record PatientRef
{
    private PatientRef(string value)
    {
        Value = value;
    }

    /// <summary>Gets the normalized reference, for example <c>PT-000123</c>.</summary>
    public string Value { get; }

    /// <summary>Creates a patient reference from user input.</summary>
    /// <param name="value">The reference. Leading and trailing white space is removed and letters are upper-cased.</param>
    /// <returns>The reference, or <see cref="DomainError.ValidationFailed"/> when it does not match the format.</returns>
    public static Result<PatientRef> Create(string? value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return new DomainError.ValidationFailed("patientRef", "A patient reference is required.");
        }

        return Format().IsMatch(normalized)
            ? new PatientRef(normalized)
            : new DomainError.ValidationFailed("patientRef", "A patient reference is PT- followed by 6 to 10 digits.");
    }

    /// <inheritdoc/>
    public override string ToString() => Value;

    [GeneratedRegex("^PT-[0-9]{6,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
