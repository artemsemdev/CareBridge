namespace CareManagement.Domain.Templates;

/// <summary>
/// One or more care plan templates are broken. <see cref="CarePlanTemplateCatalog"/> throws it while loading, so a
/// broken template stops the host at startup instead of producing wrong plans. This is a defect in the shipped
/// template files, not invalid user input, which is why it is an exception and not a <c>DomainError</c>.
/// </summary>
public sealed class CarePlanTemplateException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CarePlanTemplateException"/> class.</summary>
    public CarePlanTemplateException()
        : this("The care plan templates are invalid.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CarePlanTemplateException"/> class.</summary>
    /// <param name="message">The message.</param>
    public CarePlanTemplateException(string message)
        : base(message)
    {
        Errors = [message];
    }

    /// <summary>Initializes a new instance of the <see cref="CarePlanTemplateException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public CarePlanTemplateException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = [message];
    }

    /// <summary>Initializes a new instance of the <see cref="CarePlanTemplateException"/> class.</summary>
    /// <param name="errors">Every problem found, each naming the template file and the property.</param>
    internal CarePlanTemplateException(IReadOnlyList<string> errors)
        : base(Describe(errors))
    {
        Errors = errors;
    }

    /// <summary>
    /// Gets every problem found, for example
    /// <c>copd.v2.json: milestones[1].dueAfterDays: A milestone falls due 0 to 365 days after discharge.</c>
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    private static string Describe(IReadOnlyList<string> errors) =>
        $"The care plan templates are invalid ({errors.Count} problem(s)):{Environment.NewLine}"
        + string.Join(Environment.NewLine, errors.Select(error => $"- {error}"));
}
