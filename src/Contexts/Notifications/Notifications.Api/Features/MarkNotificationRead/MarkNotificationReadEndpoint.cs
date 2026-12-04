using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Domain.Delivery;

namespace Notifications.Api.Features.MarkNotificationRead;

/// <summary>
/// Maps <c>POST /api/v1/notifications/{id}:markRead</c>, a custom method (AIP-136): marks one notification of the caller
/// read. It is idempotent: a notification that is read already stays as it is (the first read time is kept) and the call
/// answers 200 again. It takes no If-Match: only its recipient can change a notification, and reading only ever moves one
/// way, so there is no lost update to prevent.
/// </summary>
internal sealed class MarkNotificationReadEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{id:guid}:markRead", Handle)
            .WithName("MarkNotificationRead")
            .WithSummary("Mark one of my notifications read")
            .WithDescription(
                "Marks one in-app notification of the caller read and returns it. Marking a read notification again "
                + "changes nothing and also succeeds. A notification of another user is not found (404).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(NotificationsApiExamples.MarkNotificationRead);

    private static async Task<Results<Ok<NotificationResponse>, ProblemHttpResult>> Handle(
        [Description("The notification id.")][NotEmptyGuid] Guid id,
        NotificationsDbContext db,
        ICurrentActor currentActor,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var notification = await Inbox.Of(db, currentActor.GetRequiredActor().Subject)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (notification is null)
        {
            return ApiProblems.NotFound(Inbox.NotFound(id));
        }

        // Only in-app notifications are in the inbox, and MarkRead refuses nothing else.
        if (notification.MarkRead(clock.GetUtcNow()) is ReadChange.MarkedRead)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Read at the same moment by another request of the same user: the other one's read time stands.
                db.ChangeTracker.Clear();
                notification = await Inbox.Of(db, notification.RecipientKey).AsNoTracking().SingleAsync(candidate => candidate.Id == id, cancellationToken);
            }
        }

        return TypedResults.Ok(NotificationResponse.From(notification));
    }
}
