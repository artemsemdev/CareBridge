namespace Monitoring.Domain.Common;

/// <summary>
/// Why the domain refused a command. The domain never throws for invalid input or a broken business rule; it
/// returns one of these instead. The hierarchy is closed: the private constructor allows only the nested records, so
/// a <c>switch</c> over them is complete. The API layer maps each kind to one HTTP status. The rules engine (#70) and
/// the alert lifecycle (#72) add their kinds here.
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>
    /// An input value is malformed or implausible: an unknown observation code, a unit that is not the code's unit, a
    /// value outside the plausible range, an effective time in the future. Maps to 400.
    /// </summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>unit</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;
}
