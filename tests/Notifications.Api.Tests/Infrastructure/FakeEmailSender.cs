using System.Collections.Concurrent;
using Notifications.Api.Infrastructure.Email;

namespace Notifications.Api.Tests.Infrastructure;

/// <summary>
/// The e-mail provider of the API tests: records every message it accepts, and refuses (throws for) the messages of the
/// cases a test marked failing, as an unreachable SMTP server would. Shared by the collection's tests, so each test looks
/// at the messages of its own case only.
/// </summary>
public sealed class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();
    private readonly ConcurrentDictionary<Guid, int> _attempts = new();
    private readonly ConcurrentDictionary<Guid, bool> _failingCases = new();

    /// <summary>Gets every accepted message.</summary>
    public IReadOnlyList<EmailMessage> Sent => [.. _sent];

    /// <summary>Makes every message about the case fail.</summary>
    /// <param name="caseId">The case.</param>
    public void FailFor(Guid caseId) => _failingCases[caseId] = true;

    /// <summary>The accepted messages about a case (the case id is in every subject).</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The messages.</returns>
    public IReadOnlyList<EmailMessage> SentFor(Guid caseId) =>
        [.. _sent.Where(message => message.Subject.Contains(caseId.ToString(), StringComparison.Ordinal))];

    /// <summary>How many times the e-mail of a notification was attempted, accepted or not.</summary>
    /// <param name="notificationId">The notification.</param>
    /// <returns>The attempts.</returns>
    public int AttemptsOf(Guid notificationId) => _attempts.GetValueOrDefault(notificationId);

    /// <inheritdoc />
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        _attempts.AddOrUpdate(message.NotificationId, 1, (_, count) => count + 1);
        if (_failingCases.Keys.Any(caseId => message.Subject.Contains(caseId.ToString(), StringComparison.Ordinal)))
        {
            throw new IOException("Synthetic SMTP failure: the server is unreachable.");
        }

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }
}
