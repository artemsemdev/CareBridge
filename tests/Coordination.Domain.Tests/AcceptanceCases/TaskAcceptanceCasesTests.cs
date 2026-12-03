using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.AcceptanceCases;

/// <summary>A case of <c>task/alert-to-task-mapping</c>.</summary>
public sealed class AlertTaskCase : AcceptanceCase
{
    public AlertTaskGiven Given { get; set; } = new();

    public AlertTaskThen Then { get; set; } = new();
}

public sealed class AlertTaskGiven
{
    public string AlertType { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public string? RuleCode { get; set; }

    public Guid? MilestoneId { get; set; }
}

public sealed class AlertTaskThen
{
    public string? Priority { get; set; }

    public IReadOnlyList<string> TitleContains { get; set; } = [];

    public bool KeepsCaseId { get; set; }

    public bool KeepsMilestoneId { get; set; }
}

/// <summary>A case of <c>task/task-state-transitions</c>.</summary>
public sealed class TaskTransitionCase : AcceptanceCase
{
    public Dictionary<string, JsonElement> Given { get; set; } = [];

    public Dictionary<string, JsonElement> When { get; set; } = [];

    public Dictionary<string, JsonElement> Then { get; set; } = [];

    public CareTaskStatus From => Enum.Parse<CareTaskStatus>(Given["from"].GetString()!);

    public CareTaskStatus To => Enum.Parse<CareTaskStatus>(When["to"].GetString()!);

    public bool Allowed => Then["allowed"].GetBoolean();
}

/// <summary>
/// The 18 legacy task tests (test strategy §9), ported as the catalogs <c>task/alert-to-task-mapping</c> (6 cases) and
/// <c>task/task-state-transitions</c> (12 cases) and run here against the v2 domain: every alert case through
/// <see cref="CareTask.CreateFromAlert"/>, every transition case against the state machine
/// (<see cref="CareTask.TargetStatus"/>) and an aggregate in the case's status.
/// </summary>
public sealed class TaskAcceptanceCasesTests
{
    public const string AlertCatalog = "task/alert-to-task-mapping";

    public const string TransitionCatalog = "task/task-state-transitions";

    public static TheoryData<CatalogCase<AlertTaskCase>> AlertCases =>
        AcceptanceCaseCatalog.TheoryData<AlertTaskCase>(AlertCatalog, includeSuperseded: true);

    public static TheoryData<CatalogCase<TaskTransitionCase>> TransitionCases =>
        AcceptanceCaseCatalog.TheoryData<TaskTransitionCase>(TransitionCatalog, includeSuperseded: true);

    [Fact]
    public void Catalogs_HoldTheEighteenLegacyTests() =>
        (AlertCases.Count + TransitionCases.Count).ShouldBe(18);

    [Theory]
    [MemberData(nameof(AlertCases))]
    public void AlertCase_CreatesTheExpectedTask(CatalogCase<AlertTaskCase> testCase)
    {
        var given = testCase.Case.Given;
        var then = testCase.Case.Then;
        var alert = new SourceAlert(
            Synthetic.AlertId,
            Synthetic.CaseId,
            Enum.Parse<AlertKind>(given.AlertType),
            Enum.Parse<AlertSeverity>(given.Severity),
            Synthetic.Now.AddMinutes(-5),
            given.RuleCode,
            given.MilestoneId);

        var task = CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed();

        task.ShouldSatisfyAllConditions(
            () => (then.Priority is null || task.Priority == Enum.Parse<TaskPriority>(then.Priority)).ShouldBeTrue($"priority {task.Priority}, expected {then.Priority}"),
            () => then.TitleContains.ShouldAllBe(text => task.Title.Contains(text, StringComparison.Ordinal), $"title '{task.Title}'"),
            () => (!then.KeepsCaseId || task.CaseId == Synthetic.CaseId).ShouldBeTrue("the task belongs to the alert's case"),
            () => (!then.KeepsMilestoneId || (task.MilestoneId is { } id && id == given.MilestoneId)).ShouldBeTrue("the task carries the milestone"));
    }

    [Theory]
    [MemberData(nameof(TransitionCases))]
    public void TransitionCase_IsAllowedOrRejectedAsInV06(CatalogCase<TaskTransitionCase> testCase)
    {
        var c = testCase.Case;
        var action = ActionTo(c.To);
        var task = Synthetic.TaskIn(c.From);

        var result = task.Apply(action, Synthetic.Cora, Synthetic.Now.AddMinutes(1));

        CareTask.TargetStatus(c.From, action).ShouldBe(c.Allowed ? c.To : null);
        if (c.Allowed)
        {
            result.ShouldSucceed();
            task.Status.ShouldBe(c.To);
        }
        else
        {
            result.ShouldFailWith<Transition<CareTaskStatus>, DomainError.InvalidTransition>();
            task.Status.ShouldBe(c.From);
        }
    }

    /// <summary>The v2 action that asks for a status, as the catalog's description says.</summary>
    private static CareTaskAction ActionTo(CareTaskStatus to) => to switch
    {
        CareTaskStatus.InProgress => CareTaskAction.Start,
        CareTaskStatus.Completed => CareTaskAction.Complete,
        CareTaskStatus.Deferred => CareTaskAction.Defer,
        CareTaskStatus.Open => CareTaskAction.Reopen,
        _ => CareTaskAction.Cancel,
    };
}
