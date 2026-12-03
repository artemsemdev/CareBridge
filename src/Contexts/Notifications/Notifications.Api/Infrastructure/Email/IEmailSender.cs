namespace Notifications.Api.Infrastructure.Email;

/// <summary>
/// Sends one e-mail through the configured provider (<see cref="EmailOptions.Provider"/>): SMTP to Mailpit locally
/// (<see cref="SmtpEmailSender"/>), Azure Communication Services in Azure (<see cref="AzureCommunicationEmailSender"/>).
/// </summary>
/// <remarks>
/// Public, like every type in a Wolverine handler's signature: Wolverine compiles that code into another assembly. A
/// sender throws when the provider does not accept the message; the caller records the failed attempt and retries it on
/// the notification's schedule (<c>EmailDispatcher</c>). Tests replace it with a recording or failing fake.
/// </remarks>
public interface IEmailSender
{
    /// <summary>Hands one e-mail to the provider. Returns once the provider accepted it.</summary>
    /// <param name="message">The e-mail.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the provider accepted the message.</returns>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>One plain-text e-mail from the configured sender to one recipient.</summary>
/// <param name="To">The recipient's address.</param>
/// <param name="Subject">The subject.</param>
/// <param name="TextBody">The plain-text body.</param>
/// <param name="NotificationId">The notification it delivers, sent as the <c>X-CareBridge-Notification-Id</c> header where the provider allows it.</param>
public sealed record EmailMessage(string To, string Subject, string TextBody, Guid NotificationId);
