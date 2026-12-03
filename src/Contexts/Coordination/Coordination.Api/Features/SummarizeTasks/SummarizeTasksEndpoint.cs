using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.ListTasks;
using Coordination.Api.Features.Shared;
using Coordination.Api.Features.TaskSettings;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Domain.CareTasks;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Coordination.Api.Features.SummarizeTasks;

/// <summary>
/// Maps <c>GET /api/v1/tasks:summarize</c>: the counters of the work queue (the dashboard tiles, the "my tasks" badge),
/// for everyone, one assignee (<c>me</c> for the caller) or one case. Only tasks that are not closed are counted: by
/// status, and how many of them are overdue, due soon (within <c>Coordination:Tasks:DueSoonWindow</c>, 4 hours by
/// default) and unassigned. One grouped query over <c>ix_care_tasks_status_due_at</c>.
/// </summary>
internal sealed class SummarizeTasksEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("SummarizeTasks")
            .WithSummary("Count the tasks that need work")
            .WithDescription(
                "Returns the open, in-progress and deferred tasks, and how many of them are overdue, due soon and "
                + "unassigned, for everyone, one assignee (me for the caller) or one case. Completed and canceled tasks are "
                + "not counted.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(TaskApiExamples.SummarizeTasks);

    private static async Task<Results<Ok<TaskSummaryResponse>, ProblemHttpResult>> Handle(
        [Description("Only the tasks assigned to this user: a subject, or me for the caller.")] string? assignee,
        [Description("Only the tasks of this case.")] Guid? caseId,
        SummarizeTasksHandler handler,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (caseId == Guid.Empty)
        {
            errors["caseId"] = ["The caseId must not be the empty GUID."];
        }

        var assigneeId = assignee == ListTasksEndpoint.Me ? currentActor.GetRequiredActor().Subject : assignee;
        if (assigneeId is not null && CareTask.ValidateAssignee(assigneeId) is not null)
        {
            errors["assignee"] = [$"The assignee must be me or a user's subject of 1 to {CareTask.MaxAssigneeLength} characters without white space."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        return TypedResults.Ok(await handler.HandleAsync(assigneeId, caseId, cancellationToken));
    }
}

/// <summary>Counts the tasks that are not closed by status, and the overdue, due-soon and unassigned ones.</summary>
/// <param name="db">The context.</param>
/// <param name="options">The task settings: the due-soon window.</param>
/// <param name="clock">The clock.</param>
internal sealed class SummarizeTasksHandler(CoordinationDbContext db, IOptions<TaskOptions> options, TimeProvider clock)
{
    public async Task<TaskSummaryResponse> HandleAsync(string? assigneeId, Guid? caseId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var soon = now + options.Value.DueSoonWindow;

        var tasks = db.Tasks.AsNoTracking()
            .Where(task => task.Status != CareTaskStatus.Completed && task.Status != CareTaskStatus.Canceled);
        if (assigneeId is not null)
        {
            tasks = tasks.Where(task => task.AssigneeId == assigneeId);
        }

        if (caseId is { } id)
        {
            tasks = tasks.Where(task => task.CaseId == id);
        }

        var groups = await tasks
            .GroupBy(task => task.Status)
            .Select(group => new
            {
                Status = group.Key,
                Count = group.Count(),
                Overdue = group.Count(task => task.DueAt < now),
                DueSoon = group.Count(task => task.DueAt >= now && task.DueAt < soon),
                Unassigned = group.Count(task => task.AssigneeId == null),
            })
            .ToListAsync(cancellationToken);

        int Of(CareTaskStatus status) => groups.Where(group => group.Status == status).Sum(group => group.Count);
        return new TaskSummaryResponse(
            Of(CareTaskStatus.Open),
            Of(CareTaskStatus.InProgress),
            Of(CareTaskStatus.Deferred),
            groups.Sum(group => group.Overdue),
            groups.Sum(group => group.DueSoon),
            groups.Sum(group => group.Unassigned));
    }
}

/// <summary>The response of <c>GET /api/v1/tasks:summarize</c>.</summary>
/// <param name="Open">The open tasks.</param>
/// <param name="InProgress">The tasks in progress.</param>
/// <param name="Deferred">The deferred tasks.</param>
/// <param name="Overdue">The overdue tasks.</param>
/// <param name="DueSoon">The tasks due soon.</param>
/// <param name="Unassigned">The unassigned tasks.</param>
internal sealed record TaskSummaryResponse(
    [property: Description("The open tasks: the queue.")]
    int Open,
    [property: Description("The tasks in progress.")]
    int InProgress,
    [property: Description("The deferred tasks.")]
    int Deferred,
    [property: Description("The open, in-progress and deferred tasks past their due date.")]
    int Overdue,
    [property: Description("The open, in-progress and deferred tasks due within the due-soon window (4 hours by default) and not overdue yet.")]
    int DueSoon,
    [property: Description("The open, in-progress and deferred tasks nobody is assigned to.")]
    int Unassigned)
{
    /// <summary>Gets the tasks that need work: open, in progress or deferred.</summary>
    [Description("The tasks that need work: open + inProgress + deferred.")]
    public int Total => Open + InProgress + Deferred;
}
