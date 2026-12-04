using Notifications.Api.Infrastructure.Persistence;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Features.Shared;

/// <summary>
/// The caller's inbox: the in-app notifications whose recipient key is the caller's subject (<c>sub</c>). Every inbox
/// slice starts here, so a caller never sees, counts or changes someone else's notification, nor an e-mail row: another
/// recipient's notification is a 404, exactly like one that does not exist.
/// </summary>
internal static class Inbox
{
    /// <summary>The in-app notifications of one recipient.</summary>
    /// <param name="db">The context.</param>
    /// <param name="recipientKey">The caller's subject.</param>
    /// <returns>The query.</returns>
    public static IQueryable<Notification> Of(NotificationsDbContext db, string recipientKey)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrEmpty(recipientKey);

        return db.Notifications.Where(notification => notification.RecipientKey == recipientKey && notification.Channel == NotificationChannel.InApp);
    }

    /// <summary>The problem detail of a notification that is not in the caller's inbox.</summary>
    /// <param name="id">The notification id.</param>
    /// <returns>The detail.</returns>
    public static string NotFound(Guid id) => $"Notification {id} does not exist in your inbox.";
}
