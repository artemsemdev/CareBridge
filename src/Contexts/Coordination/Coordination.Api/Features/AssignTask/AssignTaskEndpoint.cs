using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.AssignTask;

/// <summary>The request body of <c>POST /api/v1/tasks/{id}:assign</c>.</summary>
/// <param name="AssigneeId">The subject of the user who gets the task.</param>
internal sealed record AssignTaskRequest(
    [property: Description("The subject (sub) of the user who gets the task, 1 to 256 characters without white space. The same value the task's assigneeId shows.")]
    [Required]
    string? AssigneeId) : IValidatableObject
{
    /// <summary>Checks the assignee with the domain's rule.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AssigneeId is not null && CareTask.ValidateAssignee(AssigneeId) is { } invalid)
        {
            yield return new ValidationResult(invalid.Problem, [nameof(AssigneeId)]);
        }
    }
}

/// <summary>
/// Maps <c>POST /api/v1/tasks/{id}:assign</c>: assigns a task, or reassigns it, to a user, under optimistic concurrency.
/// It needs <c>coordination.assign</c> (care coordinators and the operations manager, ADR-018 §4); a coordinator takes an
/// unassigned task for themself by starting it. The status stays as it is, so an in-progress task moves to the new
/// assignee as it is. Assigning a task to its assignee changes nothing. A completed or canceled task is a <c>409</c>.
/// Publishes <c>task-assigned</c> in the same transaction (outbox).
/// </summary>
/// <remarks>
/// There is no user directory in coordination: the assignee is any subject, as the identity provider issues it. The SPA
/// offers the care team through the BFF.
/// </remarks>
internal sealed class AssignTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{id:guid}:assign", Handle)
            .WithName("AssignTask")
            .WithSummary("Assign a task")
            .WithDescription(
                "Assigns a task that is not completed or canceled to a user, or reassigns it; its status stays as it is. "
                + "Assigning it to its current assignee changes nothing. Requires If-Match with the task's ETag: 428 without "
                + "it, 412 when the task changed since it was read. A completed or canceled task is a 409.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(TaskApiExamples.AssignTask);

    private static async Task<Results<Ok<TaskResponse>, ProblemHttpResult>> Handle(
        [Description("The task id.")][NotEmptyGuid] Guid id,
        AssignTaskRequest request,
        TaskCommandRunner runner,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(
            id,
            "AssignTask",
            httpContext.Request.CheckIfMatch,
            (task, now) => task.Assign(request.AssigneeId, now).Error,
            cancellationToken);
        return TaskCommandResponses.ToHttp(result, id, httpContext.Response);
    }
}
