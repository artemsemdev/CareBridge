using System.Globalization;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Notifications.Api.Infrastructure.Email;

/// <summary>
/// Sends e-mail over SMTP with MailKit, to the server of <c>ConnectionStrings:mailpit</c>: the AppHost's Mailpit in run
/// mode, whose web inbox shows every message. One connection per message, without authentication (Mailpit accepts any
/// sender); <c>smtps://</c> uses TLS from the start, <c>smtp://</c> upgrades with STARTTLS when the server offers it
/// (Mailpit does not). The notification id travels as the <c>X-CareBridge-Notification-Id</c> header, so a test can find
/// the message of a notification.
/// </summary>
/// <param name="options">The e-mail settings: the sender.</param>
/// <param name="configuration">The configuration, for the connection string.</param>
internal sealed class SmtpEmailSender(IOptions<EmailOptions> options, IConfiguration configuration) : IEmailSender
{
    /// <summary>The header that carries the notification id.</summary>
    public const string NotificationIdHeader = "X-CareBridge-Notification-Id";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var endpoint = SmtpEndpoint.TryParse(configuration.GetConnectionString(EmailOptions.SmtpConnectionName))
            ?? throw new InvalidOperationException($"ConnectionStrings:{EmailOptions.SmtpConnectionName} is not an SMTP endpoint.");

        using var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(options.Value.SenderAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Headers.Add(NotificationIdHeader, message.NotificationId.ToString("D", CultureInfo.InvariantCulture));
        mime.Body = new TextPart("plain") { Text = message.TextBody };

        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        await client.ConnectAsync(endpoint.Host, endpoint.Port, endpoint.UseTls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable, cancellationToken);
        await client.SendAsync(new SendRequest(mime), cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
