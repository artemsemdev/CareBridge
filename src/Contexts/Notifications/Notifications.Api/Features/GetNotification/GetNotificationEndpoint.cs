using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Persistence;

namespace Notifications.Api.Features.GetNotification;

/// <summary>Maps <c>GET /api/v1/notifications/{id}</c>: one notification of the caller's inbox; anyone else's is a 404.</summary>
internal sealed class GetNotificationEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetNotification")
            .WithSummary("Get one of my notifications")
            .WithDescription("Returns one in-app notification of the caller. A notification of another user is not found (404).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(NotificationsApiExamples.GetNotification);

    private static async Task<Results<Ok<NotificationResponse>, ProblemHttpResult>> Handle(
        [Description("The notification id.")][NotEmptyGuid] Guid id,
        NotificationsDbContext db,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        var notification = await Inbox.Of(db, currentActor.GetRequiredActor().Subject)
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return notification is null
            ? ApiProblems.NotFound(Inbox.NotFound(id))
            : TypedResults.Ok(NotificationResponse.From(notification));
    }
}
