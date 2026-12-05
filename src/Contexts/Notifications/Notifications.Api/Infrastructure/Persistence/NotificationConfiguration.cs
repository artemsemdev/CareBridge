using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Notification"/> to the <c>notifications</c> table. The aggregate stays persistence-free: EF Core binds
/// its private constructor and setters, enums are stored as their names (CareBridge conventions), and the audit columns
/// and the <c>xmin</c> token are shadow properties.
/// </summary>
/// <remarks>
/// <para>Indexes, each for a query or a rule:</para>
/// <list type="bullet">
///   <item><c>ux_notifications_source_recipient_channel</c>, unique on (kind, source, recipient, channel): one
///   notification per recipient and channel for an event (an alert's, or a missed appointment's), however often the
///   event is delivered. A copy with a new message id
///   (a producer that published twice) finds the rows and creates nothing; copies handled at once race on the index, the
///   loser's transaction rolls back and its retry finds the winner's rows.</item>
///   <item><c>ix_notifications_inbox</c>, (recipient, created_at desc, id desc) for in-app rows: the inbox, newest first,
///   with its cursor.</item>
///   <item><c>ix_notifications_unread</c>, (recipient, created_at) for unread in-app rows: the unread count and
///   <c>:markAllRead</c>.</item>
/// </list>
/// </remarks>
internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    /// <summary>The filter of the in-app indexes.</summary>
    public const string InAppFilter = "channel = 'InApp'";

    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Id).ValueGeneratedNever();
        builder.Property(notification => notification.RecipientKey).HasMaxLength(RoutingPolicy.MaxUserKeyLength);
        builder.Property(notification => notification.Channel).HasMaxLength(16);
        builder.Property(notification => notification.EmailAddress).HasMaxLength(RoutingPolicy.MaxEmailAddressLength);
        builder.Property(notification => notification.Kind).HasMaxLength(32);
        builder.Property(notification => notification.SourceId);
        builder.Property(notification => notification.CaseId);
        builder.Property(notification => notification.Severity).HasMaxLength(16);
        builder.Property(notification => notification.AlertType).HasMaxLength(32);
        builder.Property(notification => notification.Subject).HasMaxLength(NotificationContent.MaxSubjectLength);
        builder.Property(notification => notification.Body).HasMaxLength(NotificationContent.MaxBodyLength);
        builder.Property(notification => notification.Link).HasMaxLength(NotificationContent.MaxLinkLength);
        builder.Property(notification => notification.CreatedAt);
        builder.Property(notification => notification.Status).HasMaxLength(16);
        builder.Property(notification => notification.SentAt);
        builder.Property(notification => notification.ReadAt);
        builder.Property(notification => notification.FailedAttempts);
        builder.Property(notification => notification.LastFailedAt);
        builder.Ignore(notification => notification.DomainEvents);
        builder.Ignore(notification => notification.IsRead);
        builder.Ignore(notification => notification.AlertId);
        builder.Ignore(notification => notification.AppointmentId);

        builder.HasIndex(notification => new { notification.Kind, notification.SourceId, notification.RecipientKey, notification.Channel })
            .HasDatabaseName("ux_notifications_source_recipient_channel")
            .IsUnique();
        builder.HasIndex(notification => new { notification.RecipientKey, notification.CreatedAt, notification.Id })
            .HasDatabaseName("ix_notifications_inbox")
            .IsDescending(false, true, true)
            .HasFilter(InAppFilter);
        builder.HasIndex(notification => new { notification.RecipientKey, notification.CreatedAt })
            .HasDatabaseName("ix_notifications_unread")
            .HasFilter(InAppFilter + " AND read_at IS NULL");
    }
}
