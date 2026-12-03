namespace Monitoring.Domain.Rules;

/// <summary>
/// One or more rule definitions are broken. <see cref="RuleCatalog"/> throws it while loading, so a broken definition
/// stops the host at startup instead of silently missing or mis-grading readings. This is a defect in the shipped
/// definition files, not invalid user input, which is why it is an exception and not a <c>DomainError</c>.
/// </summary>
public sealed class RuleCatalogException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="RuleCatalogException"/> class.</summary>
    public RuleCatalogException()
        : this("The rule definitions are invalid.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RuleCatalogException"/> class.</summary>
    /// <param name="message">The message.</param>
    public RuleCatalogException(string message)
        : base(message)
    {
        Errors = [message];
    }

    /// <summary>Initializes a new instance of the <see cref="RuleCatalogException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public RuleCatalogException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = [message];
    }

    /// <summary>Initializes a new instance of the <see cref="RuleCatalogException"/> class.</summary>
    /// <param name="errors">Every problem found, each naming the definition file and the property.</param>
    internal RuleCatalogException(IReadOnlyList<string> errors)
        : base(Describe(errors))
    {
        Errors = errors;
    }

    /// <summary>
    /// Gets every problem found, for example
    /// <c>threshold.heart-rate.v2.json: bands[1].above: The limit must lie inside the plausible range of Heart rate (20 to 300 /min).</c>
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    private static string Describe(IReadOnlyList<string> errors) =>
        $"The rule definitions are invalid ({errors.Count} problem(s)):{Environment.NewLine}"
        + string.Join(Environment.NewLine, errors.Select(error => $"- {error}"));
}
