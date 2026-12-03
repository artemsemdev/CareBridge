using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;

namespace Notifications.Api.Features.ListNotifications;

/// <summary>
/// Maps <c>GET /api/v1/notifications</c>: the caller's in-app inbox in pages (cursor pagination, API conventions
/// section 7), the newest first, the id breaking ties; <c>unread=true</c> lists the unread ones only.
/// </summary>
internal sealed class ListNotificationsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListNotifications")
            .WithSummary("List my notifications")
            .WithDescription(
                "Returns the caller's in-app notifications one page at a time, the newest first. Pass nextCursor as cursor "
                + "for the next page; unread=true lists only the unread ones, and a client that changes it starts again "
                + "from the first page. Only the caller's own notifications are listed.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(NotificationsApiExamples.ListNotifications);

    private static async Task<Ok<PagedResponse<NotificationResponse>>> Handle(
        [Description("true for unread notifications only, false for read ones only. Omit it for both.")] bool? unread,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListNotificationsHandler handler,
        ICurrentActor currentActor,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(currentActor.GetRequiredActor().Subject, unread, cursor, pageSize, cancellationToken));
}

/// <summary>
/// Reads one page of the inbox with keyset pagination: created time descending, then id descending, which the partial
/// index <c>ix_notifications_inbox</c> (recipient, created_at desc, id desc) serves. The cursor holds the last item's
/// created time and id; the unread filter is not part of it.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
internal sealed class ListNotificationsHandler(NotificationsDbContext db, CursorPaginator paginator)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "notifications.inbox";

    public async Task<PagedResponse<NotificationResponse>> HandleAsync(
        string recipientKey,
        bool? unread,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<NotificationCursor>(cursor, pageSize, CursorScope);

        var notifications = Inbox.Of(db, recipientKey);
        if (unread is { } onlyUnread)
        {
            notifications = onlyUnread
                ? notifications.Where(notification => notification.ReadAt == null)
                : notifications.Where(notification => notification.ReadAt != null);
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.CreatedAt.ToUniversalTime();
            var id = after.Id;
            notifications = notifications.Where(notification =>
                notification.CreatedAt < at || (notification.CreatedAt == at && notification.Id.CompareTo(id) < 0));
        }

        var rows = await notifications
            .AsNoTracking()
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Take(page.FetchSize)
            .ToListAsync(cancellationToken);

        return paginator.ToPage(rows.ConvertAll(NotificationResponse.From), page, item => new NotificationCursor(item.CreatedAt, item.Id));
    }
}

/// <summary>The keyset of the inbox order: the last item's created time and id.</summary>
/// <param name="CreatedAt">When the item was created.</param>
/// <param name="Id">The item's id.</param>
internal sealed record NotificationCursor(DateTimeOffset CreatedAt, Guid Id);
