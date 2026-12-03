using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;

namespace Notifications.Api.Features.CountUnreadNotifications;

/// <summary>
/// Maps <c>GET /api/v1/notifications:countUnread</c>, a read-only custom method (AIP-136): the number on the SPA's bell,
/// served by the partial index <c>ix_notifications_unread</c>.
/// </summary>
internal sealed class CountUnreadNotificationsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("CountUnreadNotifications")
            .WithSummary("Count my unread notifications")
            .WithDescription("Returns how many in-app notifications the caller has not read.")
            .AddOpenApiOperationTransformer(NotificationsApiExamples.CountUnreadNotifications);

    private static async Task<Ok<UnreadCountResponse>> Handle(
        NotificationsDbContext db,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        var count = await Inbox.Of(db, currentActor.GetRequiredActor().Subject)
            .CountAsync(notification => notification.ReadAt == null, cancellationToken);
        return TypedResults.Ok(new UnreadCountResponse(count));
    }
}
