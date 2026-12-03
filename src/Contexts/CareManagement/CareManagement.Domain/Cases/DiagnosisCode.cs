using System.Text.RegularExpressions;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Cases;

/// <summary>
/// An ICD-10-CM diagnosis code in its dotted form, for example <c>I50.9</c> (heart failure, unspecified) or
/// <c>J44.1</c>. The format is checked, not the code set: a letter, a digit, a digit or <c>A</c>/<c>B</c>, then
/// optionally a dot and 1 to 4 letters or digits. Input is trimmed and upper-cased, and the undotted form
/// (<c>I509</c>) gets its dot after the third character.
/// </summary>
public sealed partial record DiagnosisCode
{
    private DiagnosisCode(string value)
    {
        Value = value;
    }

    /// <summary>Gets the normalized code, for example <c>I50.9</c>.</summary>
    public string Value { get; }

    /// <summary>Gets the three-character category, for example <c>I50</c>; template selection matches on it (#62).</summary>
    public string Category => Value[..3];

    /// <summary>Creates a diagnosis code from user input.</summary>
    /// <param name="value">The code, dotted or not, in any case.</param>
    /// <returns>The code, or <see cref="DomainError.ValidationFailed"/> when it is not ICD-10-CM shaped.</returns>
    public static Result<DiagnosisCode> Create(string? value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return new DomainError.ValidationFailed("diagnosisCode", "A diagnosis code is required.");
        }

        if (normalized.Length > 3 && !normalized.Contains('.', StringComparison.Ordinal))
        {
            normalized = $"{normalized[..3]}.{normalized[3..]}";
        }

        return Format().IsMatch(normalized)
            ? new DiagnosisCode(normalized)
            : new DomainError.ValidationFailed("diagnosisCode", "A diagnosis code must be an ICD-10-CM code such as I50.9.");
    }

    /// <inheritdoc/>
    public override string ToString() => Value;

    [GeneratedRegex(@"^[A-Z][0-9][0-9AB](\.[0-9A-Z]{1,4})?$", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
