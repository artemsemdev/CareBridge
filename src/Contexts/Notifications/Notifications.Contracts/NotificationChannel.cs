namespace Notifications.Contracts;

/// <summary>
/// How a notification was delivered, on the wire, written as its member name. Adding, removing or renaming a value is a
/// breaking change of every event that uses it (a new event version).
/// </summary>
public enum NotificationChannel
{
    /// <summary>The recipient's in-app inbox.</summary>
    InApp,

    /// <summary>An e-mail.</summary>
    Email,
}
