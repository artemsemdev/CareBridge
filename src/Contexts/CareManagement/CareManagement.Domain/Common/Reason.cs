namespace CareManagement.Domain.Common;

/// <summary>
/// Why a coordinator put a case on hold, skipped a milestone or canceled a care plan. Free text, trimmed, between 1
/// and <see cref="MaxLength"/> characters. It may describe the patient's situation, so it is stored on the aggregate
/// but never copied into a domain event.
/// </summary>
public sealed record Reason
{
    /// <summary>The maximum length of a reason, after trimming.</summary>
    public const int MaxLength = 500;

    private Reason(string value)
    {
        Value = value;
    }

    /// <summary>Gets the trimmed text.</summary>
    public string Value { get; }

    /// <summary>Creates a reason from user input.</summary>
    /// <param name="value">The text. Leading and trailing white space is removed.</param>
    /// <param name="field">The name of the input, used in the validation error.</param>
    /// <returns>The reason, or <see cref="DomainError.ValidationFailed"/> when it is blank or too long.</returns>
    public static Result<Reason> Create(string? value, string field = "reason")
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new DomainError.ValidationFailed(field, "A reason is required.");
        }

        if (trimmed.Length > MaxLength)
        {
            return new DomainError.ValidationFailed(field, $"A reason must be at most {MaxLength} characters.");
        }

        return new Reason(trimmed);
    }

    /// <summary>Creates a reason that the domain itself writes, such as the reason for a policy cancellation.</summary>
    /// <param name="value">A non-blank constant of at most <see cref="MaxLength"/> characters.</param>
    internal static Reason FromSystem(string value) => new(value);

    /// <inheritdoc/>
    public override string ToString() => Value;
}
