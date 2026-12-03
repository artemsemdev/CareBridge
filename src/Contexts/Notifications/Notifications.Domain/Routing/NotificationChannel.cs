namespace Notifications.Domain.Routing;

/// <summary>How a notification reaches its recipient.</summary>
public enum NotificationChannel
{
    /// <summary>The recipient's in-app inbox: stored here and read through the API (and pushed live by #81).</summary>
    InApp,

    /// <summary>An e-mail to the recipient's configured address: Mailpit locally, Azure Communication Services in Azure.</summary>
    Email,
}
