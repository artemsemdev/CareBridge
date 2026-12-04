using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;

namespace Notifications.Api.Features.MarkAllNotificationsRead;

/// <summary>
/// Maps <c>POST /api/v1/notifications:markAllRead</c>, a custom method on the collection (AIP-136): marks every unread
/// notification of the caller read, in one statement, and returns how many it marked. Idempotent: a second call marks 0.
/// </summary>
/// <remarks>
/// One <c>UPDATE</c>, through <c>ExecuteUpdate</c>, which bypasses the change tracker: it sets the audit columns itself
/// (<c>updated_at</c>, <c>updated_by</c>), and PostgreSQL moves each row's <c>xmin</c>. A notification created while it
/// runs stays unread.
/// </remarks>
internal sealed class MarkAllNotificationsReadEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("MarkAllNotificationsRead")
            .WithSummary("Mark all my notifications read")
            .WithDescription("Marks every unread in-app notification of the caller read, and returns how many were marked. Calling it again marks 0.")
            .AddOpenApiOperationTransformer(NotificationsApiExamples.MarkAllNotificationsRead);

    private static async Task<Ok<MarkAllReadResponse>> Handle(
        NotificationsDbContext db,
        ICurrentActor currentActor,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var subject = currentActor.GetRequiredActor().Subject;
        var now = clock.GetUtcNow();
        var marked = await Inbox.Of(db, subject)
            .Where(notification => notification.ReadAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(notification => notification.ReadAt, now)
                    .SetProperty(notification => EF.Property<DateTimeOffset>(notification, AuditColumns.UpdatedAt), now)
                    .SetProperty(notification => EF.Property<string?>(notification, AuditColumns.UpdatedBy), subject),
                cancellationToken);
        return TypedResults.Ok(new MarkAllReadResponse(marked));
    }
}
