using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.SummarizeTasks;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.CareTasks;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// <c>GET /api/v1/tasks</c> and <c>GET /api/v1/tasks:summarize</c>: the work-queue order (earliest due, then most urgent,
/// then id), every filter, cursor pages that never skip or repeat a task, and the counters. Each test works on cases of
/// its own, so the tests that share the database do not see each other's tasks.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class TaskQueryTests(CoordinationApiFactory factory)
{
    private static readonly DateTimeOffset Tomorrow = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(1);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_IsInWorkQueueOrder_EarliestDueFirst_ThenMostUrgent()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var lateLow = await Create(cora, caseId, "low", Tomorrow.AddHours(10));
        var earlyLow = await Create(cora, caseId, "low", Tomorrow.AddHours(8));
        var earlyUrgent = await Create(cora, caseId, "urgent", Tomorrow.AddHours(8));
        var middleHigh = await Create(cora, caseId, "high", Tomorrow.AddHours(9));

        var page = await TaskApi.ListAsync(cora, $"caseId={caseId}");

        page.Items.Select(task => task.Id).ShouldBe([earlyUrgent.Id, earlyLow.Id, middleHigh.Id, lateLow.Id]);
        page.HasMore.ShouldBeFalse();
    }

    [IntegrationFact]
    public async Task List_InPages_ReturnsEveryTaskOnce_InOrder()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var created = new List<Guid>();
        string[] priorities = ["low", "medium", "high", "urgent"];
        for (var index = 0; index < 7; index++)
        {
            // Three due dates, several priorities each, so the keyset's every column breaks a tie somewhere.
            created.Add((await Create(cora, caseId, priorities[index % 4], Tomorrow.AddHours(index % 3))).Id);
        }

        var expected = (await TaskApi.ListAsync(cora, $"caseId={caseId}&pageSize=100")).Items.Select(task => task.Id).ToList();
        var paged = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await TaskApi.ListAsync(cora, $"caseId={caseId}&pageSize=3" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));
            paged.AddRange(page.Items.Select(task => task.Id));
            cursor = page.HasMore ? page.NextCursor : null;
        }
        while (cursor is not null);

        paged.ShouldBe(expected);
        paged.ShouldBe(created, ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task List_Filters_ByAssigneeStatusTypePriorityAndDueDate()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var casey = factory.CreateClient(TaskApi.Casey);
        var caseId = Guid.CreateVersion7();
        var mine = await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "high", Tomorrow), "start");
        var caseys = await TaskApi.AssignedAsync(cora, await Create(cora, caseId, "low", Tomorrow.AddDays(2)), TaskApi.Casey);
        var unassigned = await Create(cora, caseId, "medium", Tomorrow.AddDays(1));
        var canceled = await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "urgent", Tomorrow.AddDays(3)), "cancel");

        async Task<IEnumerable<Guid>> Ids(HttpClient client, string filter) =>
            (await TaskApi.ListAsync(client, $"caseId={caseId}&{filter}")).Items.Select(task => task.Id);

        (await Ids(cora, "assignee=me")).ShouldBe([mine.Id]);
        (await Ids(casey, "assignee=me")).ShouldBe([caseys.Id]);
        (await Ids(cora, $"assignee={TaskApi.Casey.Subject}")).ShouldBe([caseys.Id]);
        (await Ids(cora, "unassigned=true")).ShouldBe([unassigned.Id, canceled.Id]);
        (await Ids(cora, "unassigned=false")).ShouldBe([mine.Id, caseys.Id]);
        (await Ids(cora, "status=open&status=inProgress")).ShouldBe([mine.Id, unassigned.Id, caseys.Id]);
        (await Ids(cora, "status=canceled")).ShouldBe([canceled.Id]);
        (await Ids(cora, "priority=urgent&priority=low")).ShouldBe([caseys.Id, canceled.Id]);
        (await Ids(cora, "type=manual")).Count().ShouldBe(4);
        (await Ids(cora, "type=alertFollowUp")).ShouldBeEmpty();
        (await Ids(cora, $"dueBefore={Uri.EscapeDataString(Tomorrow.AddDays(2).ToString("O"))}")).ShouldBe([mine.Id, unassigned.Id]);
        (await Ids(cora, "overdue=true")).ShouldBeEmpty();
        (await Ids(cora, "overdue=false")).Count().ShouldBe(4);
    }

    [IntegrationFact]
    public async Task List_Overdue_HasOpenTasksPastTheirDueDate_NotClosedOnes()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var overdue = await Create(cora, caseId, "high", DateTimeOffset.UtcNow.AddSeconds(3));
        var closed = await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "high", DateTimeOffset.UtcNow.AddSeconds(3)), "cancel");
        await Create(cora, caseId, "high", Tomorrow.AddDays(5));

        var found = await CareBridge.BuildingBlocks.Testing.Waiting.Eventually.ReturnsAsync(
            async _ => (await TaskApi.ListAsync(cora, $"caseId={caseId}&overdue=true")).Items,
            items => items.Count > 0,
            TimeSpan.FromSeconds(30),
            "the first task passes its due date",
            cancellationToken: CancellationToken);

        found.ShouldHaveSingleItem().Id.ShouldBe(overdue.Id);
        found[0].Overdue.ShouldBeTrue();
        (await TaskApi.GetAsync(cora, closed.Id)).Overdue.ShouldBeFalse("a canceled task is never overdue");
    }

    public static TheoryData<string, string> InvalidFilters => new()
    {
        { "status=done", "status" },
        { "status=Open", "status" },
        { "type=task", "type" },
        { "priority=critical", "priority" },
        { "caseId=00000000-0000-0000-0000-000000000000", "caseId" },
        { "assignee=two%20words", "assignee" },
        { "assignee=me&unassigned=true", "unassigned" },
        { "cursor=not-a-cursor", "cursor" },
        { "pageSize=0", "pageSize" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidFilters))]
    public async Task List_InvalidFilter_Returns400OnTheParameter(string query, string parameter)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/tasks?{query}", CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(parameter);
    }

    [IntegrationFact]
    public async Task Summarize_CountsTheTasksThatNeedWork()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "high", DateTimeOffset.UtcNow.AddHours(1)), "start");
        await Create(cora, caseId, "low", DateTimeOffset.UtcNow.AddHours(2));
        await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "low", Tomorrow.AddDays(3)), "defer");
        await TaskApi.ChangedAsync(cora, await Create(cora, caseId, "low", Tomorrow.AddDays(3)), "cancel");

        var summary = await SummarizeAsync(cora, $"caseId={caseId}");
        var mine = await SummarizeAsync(cora, $"caseId={caseId}&assignee=me");

        summary.ShouldBe(new TaskSummaryResponse(Open: 1, InProgress: 1, Deferred: 1, Overdue: 0, DueSoon: 2, Unassigned: 2));
        summary.Total.ShouldBe(3);
        mine.ShouldBe(new TaskSummaryResponse(Open: 0, InProgress: 1, Deferred: 0, Overdue: 0, DueSoon: 1, Unassigned: 0));
    }

    [IntegrationFact]
    public async Task Summarize_TheEmptyCase_Returns400()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/tasks:summarize?caseId={Guid.Empty}", CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain("caseId");
    }

    private static Task<Coordination.Api.Features.Shared.TaskResponse> Create(HttpClient client, Guid caseId, string priority, DateTimeOffset dueAt) =>
        TaskApi.CreateAsync(client, TaskApi.NewTask(caseId, priority, dueAt));

    private static async Task<TaskSummaryResponse> SummarizeAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"/api/v1/tasks:summarize?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<TaskSummaryResponse>(TaskApi.Json, CancellationToken)).ShouldNotBeNull();
    }
}
