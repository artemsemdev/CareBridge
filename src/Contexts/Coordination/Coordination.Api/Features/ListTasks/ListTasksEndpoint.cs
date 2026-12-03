using System.ComponentModel;
using System.Text.Json;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.ListTasks;

/// <summary>The validated filters of the task list; an empty list means no filter on that field.</summary>
/// <param name="AssigneeId">The assignee's subject (<c>me</c> already resolved), or <see langword="null"/> for anyone.</param>
/// <param name="Unassigned">Only unassigned (<see langword="true"/>) or only assigned tasks.</param>
/// <param name="Statuses">The statuses to include.</param>
/// <param name="Types">The task types to include.</param>
/// <param name="Priorities">The priorities to include.</param>
/// <param name="CaseId">The case, or <see langword="null"/> for every case.</param>
/// <param name="DueBefore">Only tasks due before this instant.</param>
/// <param name="Overdue">Only overdue (<see langword="true"/>) or only tasks that are not overdue.</param>
internal sealed record TaskListFilter(
    string? AssigneeId,
    bool? Unassigned,
    IReadOnlyList<CareTaskStatus> Statuses,
    IReadOnlyList<TaskType> Types,
    IReadOnlyList<TaskPriority> Priorities,
    Guid? CaseId,
    DateTimeOffset? DueBefore,
    bool? Overdue);

/// <summary>
/// Maps <c>GET /api/v1/tasks</c>: the work queue in pages (cursor pagination, API conventions section 7), in queue order:
/// the earliest due first, then the most urgent, the id breaking ties. Filters combine with AND, and the repeatable ones
/// (<c>status</c>, <c>type</c>, <c>priority</c>) with OR among their values. <c>assignee=me</c> is the caller's own
/// queue. Every item carries its <c>etag</c>, so a client can act on a task straight from the list. A filter that is not
/// valid is a <c>400</c> validation problem on that parameter.
/// </summary>
internal sealed class ListTasksEndpoint : IEndpoint
{
    /// <summary>The <c>assignee</c> value that stands for the caller.</summary>
    public const string Me = "me";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListTasks")
            .WithSummary("List tasks")
            .WithDescription(
                "Returns tasks one page at a time in work-queue order: the earliest due first, then the most urgent; the "
                + "id breaks ties. Pass nextCursor as cursor for the next page. Filters combine with AND; status, type and "
                + "priority can be repeated and match any of their values. assignee=me lists the caller's own tasks. A "
                + "client that changes the filters starts again from the first page.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(TaskApiExamples.ListTasks);

    private static async Task<Results<Ok<PagedResponse<TaskResponse>>, ProblemHttpResult>> Handle(
        [Description("Only the tasks assigned to this user: a subject, or me for the caller.")] string? assignee,
        [Description("true for the tasks nobody is assigned to, false for the assigned ones. Not together with assignee.")] bool? unassigned,
        [Description("Only tasks in these statuses: open, inProgress, completed, deferred, canceled. Repeat the parameter for several: status=open&status=inProgress.")] string[]? status,
        [Description("Only tasks of these types: alertFollowUp, missedMilestoneFollowUp, manual. Repeat the parameter for several.")] string[]? type,
        [Description("Only tasks of these priorities: low, medium, high, urgent. Repeat the parameter for several.")] string[]? priority,
        [Description("Only the tasks of this case.")] Guid? caseId,
        [Description("Only tasks due before this instant (RFC 3339, for example 2026-12-02T00:00:00Z).")] DateTimeOffset? dueBefore,
        [Description("true for overdue tasks only (not completed or canceled, and past their due date), false for the others.")] bool? overdue,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListTasksHandler handler,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var statuses = Parse<CareTaskStatus>(status, "status", errors);
        var types = Parse<TaskType>(type, "type", errors);
        var priorities = Parse<TaskPriority>(priority, "priority", errors);
        if (caseId == Guid.Empty)
        {
            errors["caseId"] = ["The caseId must not be the empty GUID."];
        }

        var assigneeId = assignee == Me ? currentActor.GetRequiredActor().Subject : assignee;
        if (assigneeId is not null && CareTask.ValidateAssignee(assigneeId) is not null)
        {
            errors["assignee"] = [$"The assignee must be me or a user's subject of 1 to {CareTask.MaxAssigneeLength} characters without white space."];
        }
        else if (assigneeId is not null && unassigned is not null)
        {
            errors["unassigned"] = ["Filter by assignee or by unassigned, not both."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new TaskListFilter(assigneeId, unassigned, statuses, types, priorities, caseId, dueBefore, overdue);
        return TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken));
    }

    /// <summary>
    /// Parses the camelCase names of an enum, exactly as the API writes them; a number or another spelling is an error on
    /// the parameter.
    /// </summary>
    internal static List<TEnum> Parse<TEnum>(string[]? values, string parameter, Dictionary<string, string[]> errors)
        where TEnum : struct, Enum
    {
        var names = Enum.GetValues<TEnum>().ToDictionary(value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), StringComparer.Ordinal);
        var parsed = new List<TEnum>();
        foreach (var value in values ?? [])
        {
            if (value is not null && names.TryGetValue(value, out var member))
            {
                if (!parsed.Contains(member))
                {
                    parsed.Add(member);
                }
            }
            else
            {
                errors[parameter] = [$"The {parameter} must be one of: {string.Join(", ", names.Keys)}."];
            }
        }

        return parsed;
    }
}
