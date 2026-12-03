using Monitoring.Domain.Common;

namespace Monitoring.Domain.Alerts;

/// <summary>
/// What was done about an alert when it was resolved: free text, trimmed, 1 to <see cref="MaxLength"/> characters. It may
/// describe the patient, so it is stored on the alert and shown through the API, but never copied into a domain or
/// integration event, a log or a metric.
/// </summary>
public sealed record ResolutionNote
{
    /// <summary>The maximum length of a note, after trimming.</summary>
    public const int MaxLength = 1000;

    private ResolutionNote(string value)
    {
        Value = value;
    }

    /// <summary>Gets the trimmed text.</summary>
    public string Value { get; }

    /// <summary>Creates a note from user input.</summary>
    /// <param name="value">The text. Leading and trailing white space is removed.</param>
    /// <returns>The note, or <see cref="DomainError.ValidationFailed"/> on <c>note</c> when it is blank or too long.</returns>
    public static Result<ResolutionNote> Create(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new DomainError.ValidationFailed("note", "A resolution note is required.");
        }

        if (trimmed.Length > MaxLength)
        {
            return new DomainError.ValidationFailed("note", $"A resolution note must be at most {MaxLength} characters.");
        }

        return new ResolutionNote(trimmed);
    }

    /// <inheritdoc/>
    public override string ToString() => Value;
}
