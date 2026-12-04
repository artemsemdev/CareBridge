using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.AcceptanceCases;

/// <summary>A case of <c>appointment/appointment-state-transitions</c>.</summary>
public sealed class AppointmentTransitionCase : AcceptanceCase
{
    public Dictionary<string, JsonElement> Given { get; set; } = [];

    public Dictionary<string, JsonElement> When { get; set; } = [];

    public Dictionary<string, JsonElement> Then { get; set; } = [];

    public AppointmentStatus From => Enum.Parse<AppointmentStatus>(Given["from"].GetString()!);

    public AppointmentStatus To => Enum.Parse<AppointmentStatus>(When["to"].GetString()!);

    public bool Allowed => Then["allowed"].GetBoolean();
}

/// <summary>
/// The 11 legacy appointment tests (test strategy §9), ported as the catalog
/// <c>appointment/appointment-state-transitions</c> and run here against the v2 domain: every case against the state
/// machine (<see cref="Appointment.TargetStatus"/>) and an aggregate in the case's status, before the start time so a
/// booking is not refused for being late.
/// </summary>
public sealed class AppointmentAcceptanceCasesTests
{
    public const string TransitionCatalog = "appointment/appointment-state-transitions";

    public static TheoryData<CatalogCase<AppointmentTransitionCase>> TransitionCases =>
        AcceptanceCaseCatalog.TheoryData<AppointmentTransitionCase>(TransitionCatalog, includeSuperseded: true);

    [Fact]
    public void Catalog_HoldsTheElevenLegacyTests() =>
        TransitionCases.Count.ShouldBe(11);

    [Theory]
    [MemberData(nameof(TransitionCases))]
    public void TransitionCase_IsAllowedOrRejectedAsInV06(CatalogCase<AppointmentTransitionCase> testCase)
    {
        var c = testCase.Case;
        var action = ActionTo(c.To);
        var appointment = Synthetic.AppointmentIn(c.From);

        var result = appointment.Apply(action, Synthetic.Cora, MissedAppointmentPolicy.Default, Synthetic.Now.AddMinutes(1));

        Appointment.TargetStatus(c.From, action).ShouldBe(c.Allowed ? c.To : null);
        if (c.Allowed)
        {
            result.ShouldSucceed();
            appointment.Status.ShouldBe(c.To);
        }
        else
        {
            result.ShouldFailWith<Transition<AppointmentStatus>, DomainError.InvalidTransition>();
            appointment.Status.ShouldBe(c.From);
            appointment.DomainEvents.ShouldBeEmpty();
        }
    }

    /// <summary>The v2 action that asks for a status, as the catalog's description says.</summary>
    private static AppointmentAction ActionTo(AppointmentStatus to) => to switch
    {
        AppointmentStatus.Booked => AppointmentAction.Book,
        AppointmentStatus.Completed => AppointmentAction.Complete,
        AppointmentStatus.NoShow => AppointmentAction.MarkNoShow,
        AppointmentStatus.Canceled => AppointmentAction.Cancel,
        _ => throw new ArgumentOutOfRangeException(nameof(to), to, "No action asks for this status."),
    };
}
