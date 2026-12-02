namespace Contracts.Tests.Phi;

/// <summary>
/// The PHI-minimization rules that every integration event payload must follow. The rules and the reasoning behind
/// them are documented in <c>docs/architecture/event-contract-policy.md</c> ("PHI policy"); keep the two in sync.
/// </summary>
internal sealed class PhiPolicy
{
    /// <summary>
    /// The policy for the real events. <see cref="Exceptions"/> is the reviewed allowlist: add an entry only with a
    /// justification that a reviewer has accepted in the PR, keyed as <c>&lt;message type&gt;:&lt;path&gt;</c>,
    /// for example <c>carebridge.monitoring.alert-raised.v1:$.ruleText</c>.
    /// </summary>
    public static PhiPolicy Default { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal));

    public PhiPolicy(IReadOnlyDictionary<string, string> exceptions)
    {
        Exceptions = exceptions;
    }

    /// <summary>
    /// Name words that identify a person, contact details, dates of birth, other HIPAA identifiers or free text.
    /// A property whose CLR name or JSON name contains one of these words (as a whole PascalCase or camelCase word)
    /// is rejected, whatever its type.
    /// </summary>
    public static IReadOnlySet<string> ForbiddenNameWords { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Names of people
        "Name", "Names", "Surname", "Nickname", "Initials",

        // Contact details and location
        "Email", "Mail", "Phone", "Telephone", "Mobile", "Fax", "Address", "Street", "City", "Zip", "Postal",
        "Postcode",

        // Dates of birth and age
        "Dob", "Birth", "Birthday", "Birthdate", "Age",

        // Other HIPAA identifiers
        "Ssn", "Mrn", "Insurance", "License", "Passport",

        // Free text and narrative
        "Note", "Notes", "Comment", "Comments", "Description", "Narrative", "Text", "Body", "Message", "Remark",
        "Remarks", "Summary", "Title", "Subject",
    };

    /// <summary>
    /// The last word a <see cref="string"/> property's name must end with: a string is allowed only as a code or key
    /// from a known value set, never as free text.
    /// </summary>
    public static IReadOnlySet<string> AllowedStringSuffixes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Code", "Codes", "Key", "Keys",
    };

    /// <summary>
    /// The scalar field kinds an event may carry, besides enums, code strings, nested records and collections of
    /// these.
    /// </summary>
    public static IReadOnlySet<Type> AllowedScalarTypes { get; } = new HashSet<Type>
    {
        typeof(Guid),
        typeof(bool),
        typeof(byte),
        typeof(short),
        typeof(int),
        typeof(long),
        typeof(decimal),
        typeof(double),
        typeof(DateTimeOffset),
        typeof(DateOnly),
        typeof(TimeSpan),
    };

    /// <summary>Gets the reviewed exceptions, keyed by <c>&lt;message type&gt;:&lt;path&gt;</c>, with their justification.</summary>
    public IReadOnlyDictionary<string, string> Exceptions { get; }
}
