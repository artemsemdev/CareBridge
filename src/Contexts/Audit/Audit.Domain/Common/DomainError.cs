namespace Audit.Domain.Common;

/// <summary>
/// Why the domain refused an input. The domain never throws for invalid input; it returns one of these instead. The
/// hierarchy is closed: the private constructor allows only the nested records, so a <c>switch</c> over them is
/// complete. The API maps a validation failure to <c>400</c>; the audit consumer treats it as a broken contract of the
/// event it handles (dead-lettered, never retried).
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>
    /// An input value is malformed: an empty event id, an event type that is not a contract name, a payload that is not
    /// a JSON object, a date range whose start is after its end. Maps to 400.
    /// </summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>eventType</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;
}
