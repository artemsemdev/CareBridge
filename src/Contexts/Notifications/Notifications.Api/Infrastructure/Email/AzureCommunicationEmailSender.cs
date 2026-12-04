using System.Globalization;
using Azure;
using Azure.Communication.Email;
using Azure.Core;
using Microsoft.Extensions.Options;
using AcsEmailMessage = Azure.Communication.Email.EmailMessage;

namespace Notifications.Api.Infrastructure.Email;

/// <summary>
/// Sends e-mail through Azure Communication Services Email, passwordless: the client signs in with the host's
/// <see cref="TokenCredential"/>, the container app's user-assigned managed identity in Azure (#60), which has a role on
/// the Communication Services resource (infra/azure). No connection string and no access key exist anywhere.
/// </summary>
/// <remarks>
/// <see cref="WaitUntil.Started"/>: the call returns once the service accepted the message (HTTP 202), the same point at
/// which SMTP returns, so <c>notification-sent</c> means "accepted by the provider" for both. The service delivers it, or
/// reports a bounce, asynchronously; reading the delivery report is not part of #80. Never run: the project is not
/// deployed (docs/deployment/azure.md), so this path is covered by its unit test with a fake client only.
/// </remarks>
internal sealed class AzureCommunicationEmailSender : IEmailSender
{
    private readonly EmailClient _client;
    private readonly IOptions<EmailOptions> _options;

    /// <summary>Initializes the sender with a client for the configured endpoint.</summary>
    /// <param name="options">The e-mail settings: the endpoint and the sender.</param>
    /// <param name="credential">The host's credential.</param>
    public AzureCommunicationEmailSender(IOptions<EmailOptions> options, TokenCredential credential)
        : this(options, new EmailClient(new Uri(options.Value.AzureCommunicationServices.Endpoint!), credential))
    {
    }

    /// <summary>Initializes the sender with a client, for tests.</summary>
    /// <param name="options">The e-mail settings: the sender.</param>
    /// <param name="client">The client.</param>
    internal AzureCommunicationEmailSender(IOptions<EmailOptions> options, EmailClient client)
    {
        _options = options;
        _client = client;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var email = new AcsEmailMessage(
            _options.Value.SenderAddress,
            message.To,
            new EmailContent(message.Subject) { PlainText = message.TextBody });
        email.Headers.Add(SmtpEmailSender.NotificationIdHeader, message.NotificationId.ToString("D", CultureInfo.InvariantCulture));

        await _client.SendAsync(WaitUntil.Started, email, cancellationToken);
    }
}
