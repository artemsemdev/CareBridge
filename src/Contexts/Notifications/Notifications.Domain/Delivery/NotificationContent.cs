using Notifications.Domain.Common;

namespace Notifications.Domain.Delivery;

/// <summary>
/// What a notification says, rendered from its kind's templates when it is created: a subject (the in-app title and the
/// e-mail subject), a body and the path of the SPA page it links to. The templates see identifiers, codes and instants
/// only (the PHI guard of the template catalog), so the content never carries a reading, a name or a note.
/// </summary>
public sealed record NotificationContent
{
    /// <summary>The longest subject.</summary>
    public const int MaxSubjectLength = 200;

    /// <summary>The longest body.</summary>
    public const int MaxBodyLength = 4000;

    /// <summary>The longest link.</summary>
    public const int MaxLinkLength = 500;

    private NotificationContent(string subject, string body, string link)
    {
        Subject = subject;
        Body = body;
        Link = link;
    }

    /// <summary>Gets the subject: one line.</summary>
    public string Subject { get; }

    /// <summary>Gets the body: plain text.</summary>
    public string Body { get; }

    /// <summary>Gets the path of the SPA page the notification links to, for example <c>/alerts?caseId=...</c>.</summary>
    public string Link { get; }

    /// <summary>Checks rendered content: a non-blank single-line subject, a non-blank body and a site-relative link.</summary>
    /// <param name="subject">The subject; trimmed.</param>
    /// <param name="body">The body; trimmed.</param>
    /// <param name="link">The link, a path that starts with a single <c>/</c>.</param>
    /// <returns>The content, or a validation failure on the field.</returns>
    public static Result<NotificationContent> Create(string? subject, string? body, string? link)
    {
        var trimmedSubject = subject?.Trim() ?? string.Empty;
        if (trimmedSubject.Length is 0 or > MaxSubjectLength || trimmedSubject.Contains('\n', StringComparison.Ordinal) || trimmedSubject.Contains('\r', StringComparison.Ordinal))
        {
            return new DomainError.ValidationFailed("subject", $"The subject must be one line of 1 to {MaxSubjectLength} characters.");
        }

        var trimmedBody = body?.Trim() ?? string.Empty;
        if (trimmedBody.Length is 0 or > MaxBodyLength)
        {
            return new DomainError.ValidationFailed("body", $"The body must have 1 to {MaxBodyLength} characters.");
        }

        if (link is null || link.Length > MaxLinkLength || !link.StartsWith('/') || link.StartsWith("//", StringComparison.Ordinal))
        {
            return new DomainError.ValidationFailed("link", $"The link must be a site-relative path of at most {MaxLinkLength} characters.");
        }

        return new NotificationContent(trimmedSubject, trimmedBody, link);
    }
}
