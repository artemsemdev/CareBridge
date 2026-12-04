using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Features.Shared;
using Coordination.Api.Features.TaskSettings;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Coordination.Api.Features.CreateTask;

/// <summary>
/// The request body of <c>POST /api/v1/tasks</c>. The case, title and priority are required; the formats and ranges are
/// the domain's (<see cref="CareTask.CreateManual"/>), checked in <see cref="Validate"/> and, for the due date, which
/// needs the current time, by the handler.
/// </summary>
/// <param name="CaseId">The case.</param>
/// <param name="Title">The title.</param>
/// <param name="Description">What to do.</param>
/// <param name="Priority">How urgent it is.</param>
/// <param name="DueAt">When it is due.</param>
internal sealed record CreateTaskRequest(
    [property: Description("The case the task belongs to.")]
    [Required]
    Guid? CaseId,
    [property: Description("A short title for the queue, 1 to 200 characters after trimming. Keep clinical detail out of it: it is shown in lists.")]
    [Required]
    string? Title,
    [property: Description("What to do, at most 2000 characters after trimming. Stored in coordination, never published in an event.")]
    string? Description,
    [property: Description("How urgent the task is: low, medium, high or urgent.")]
    [Required]
    TaskPriority? Priority,
    [property: Description("When the task is due, in the future and at most 365 days ahead. Omit it for the priority's SLA from now.")]
    DateTimeOffset? DueAt) : IValidatableObject
{
    /// <summary>Checks the fields with the domain's rules, so the API and the domain cannot disagree.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CaseId == Guid.Empty)
        {
            yield return new ValidationResult("The caseId must not be the empty GUID.", [nameof(CaseId)]);
        }

        if (Title is not null && CareTask.ValidateTitle(Title) is { } title)
        {
            yield return new ValidationResult(title.Problem, [nameof(Title)]);
        }

        if (CareTask.ValidateDescription(Description) is { } description)
        {
            yield return new ValidationResult(description.Problem, [nameof(Description)]);
        }
    }
}

/// <summary>
/// Maps <c>POST /api/v1/tasks</c>: a coordinator creates a task for a case (PRD FR-5). It is Open and unassigned; its due
/// date is the request's or the priority's SLA from now. Returns <c>201</c> with <c>Location</c>, <c>ETag</c> and the
/// task, and publishes <c>task-created</c> in the same transaction (outbox). The <c>Idempotency-Key</c> header is required:
/// a retry replays the first response instead of creating a second task.
/// </summary>
internal sealed class CreateTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("CreateTask")
            .WithSummary("Create a task")
            .WithDescription(
                "Creates an open, unassigned task for a case, due at dueAt or, without one, the priority's SLA from now "
                + "(urgent 1 hour, high 4 hours, medium 24 hours, low 72 hours by default). Requires an Idempotency-Key so "
                + "that a retry does not create a second task.")
            .ProducesValidationProblem()
            .WithIdempotency(required: true)
            .WithEntityTag()
            .AddOpenApiOperationTransformer(TaskApiExamples.CreateTask);

    private static async Task<Results<Created<TaskResponse>, ProblemHttpResult>> Handle(
        CreateTaskRequest request,
        CreateTaskHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        if (result.Value is not TaskResponse created)
        {
            return DomainProblems.ToProblem(result.Error!);
        }

        response.SetEntityTag(created.Etag);
        return TypedResults.Created($"/api/v1/tasks/{created.Id}", created);
    }
}

/// <summary>Creates a manual task and stages its <c>task-created</c> in the same transaction.</summary>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="unitOfWork">Commits the task and the outbox.</param>
/// <param name="options">The task settings: the SLAs.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="clock">The clock, at the database's precision.</param>
internal sealed class CreateTaskHandler(
    CoordinationDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    IOptions<TaskOptions> options,
    CoordinationMetrics metrics,
    TimeProvider clock)
{
    public async Task<Result<TaskResponse>> HandleAsync(CreateTaskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = CoordinationTelemetry.ActivitySource.StartActivity("CreateTask");
        activity?.SetTag(CoordinationTelemetry.CaseIdAttribute, request.CaseId);

        var now = clock.GetUtcNow();
        var created = CareTask.CreateManual(
            request.CaseId.GetValueOrDefault(),
            request.Title,
            request.Description,
            request.Priority.GetValueOrDefault(),
            // Stored with PostgreSQL's microsecond precision: the response and the next read agree.
            request.DueAt is { } dueAt ? DatabasePrecisionTimeProvider.Truncate(dueAt.ToUniversalTime()) : null,
            options.Value.Sla,
            now);
        if (created.Value is not CareTask task)
        {
            return created.Error!;
        }

        activity?.SetTag(CoordinationTelemetry.TaskIdAttribute, task.Id);
        db.Tasks.Add(task);
        await events.PublishAllAsync(IntegrationEventMapper.Map(task, task.DequeueDomainEvents()), cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.Created(task);
        return TaskResponse.From(task, db.VersionOf(task), now);
    }
}
