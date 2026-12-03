using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareManagement.Api.Features.OpenCase;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Policies;
using CareManagement.Domain.Templates;
using Case = CareManagement.Domain.Cases.Case;
using Published = CareManagement.Contracts;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// The mapping from domain events to integration events (#65): which domain events publish, which fields travel, and that
/// nothing identifying the patient or free text reaches the payload as it is serialized on the wire. No Docker.
/// </summary>
public sealed class IntegrationEventMapperTests
{
    private const string PatientReference = "PT-000123";
    private const string Diagnosis = "I50.9";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);
    private static readonly CarePlanTemplateCatalog Templates = CarePlanTemplateCatalog.LoadEmbedded();

    [Fact]
    public void Intake_PublishesCaseOpened_TheActivation_AndThePlan_InOrder()
    {
        var (@case, plan) = OpenCase();

        var events = IntegrationEventMapper.Map([.. @case.DequeueDomainEvents(), .. plan.DequeueDomainEvents()], plan);

        events.Select(e => e.GetType()).ShouldBe([typeof(Published.CaseOpened), typeof(Published.CaseStatusChanged), typeof(Published.CarePlanActivated)]);
        events[0].ShouldBe(new Published.CaseOpened(@case.Id, @case.DischargeDate.Value, Now));
        events[1].ShouldBe(new Published.CaseStatusChanged(@case.Id, Published.CaseStatus.Active, Published.CaseStatus.Open, Now));

        var activated = events[2].ShouldBeOfType<Published.CarePlanActivated>();
        activated.CarePlanId.ShouldBe(plan.Id);
        activated.CaseId.ShouldBe(@case.Id);
        activated.TemplateCode.ShouldBe("heart-failure");
        activated.TemplateVersion.ShouldBe(plan.Template.Version);
        activated.ActivatedAt.ShouldBe(Now);
        activated.Milestones.ShouldBe(
            [.. plan.Milestones.Select(m => new Published.PlannedMilestone(m.Id, m.Code, IntegrationEventMapper.Map(m.Kind), m.DueDate))]);
    }

    [Fact]
    public void Intake_Payloads_CarryNoPatientReference_DiagnosisOrTitles()
    {
        var (@case, plan) = OpenCase();

        var events = IntegrationEventMapper.Map([.. @case.DequeueDomainEvents(), .. plan.DequeueDomainEvents()], plan);

        // As the outbox serializes them: the contract wire format.
        var wire = string.Join('\n', events.Select(e => JsonSerializer.Serialize(e, e.GetType(), IntegrationEventJson.Options)));
        wire.ShouldNotContain(PatientReference);
        wire.ShouldNotContain("patientRef", Shouldly.Case.Insensitive);
        wire.ShouldNotContain(Diagnosis);
        wire.ShouldNotContain("I50");
        foreach (var milestone in plan.Milestones)
        {
            wire.ShouldNotContain(milestone.Title);
        }
    }

    [Fact]
    public void Closing_PublishesTheStatusChange_WithoutTheOutcome_AndNothingForTheCanceledPlan()
    {
        var (@case, plan) = OpenCase(dequeue: true);
        CaseLifecyclePolicy.CloseCase(@case, plan, CaseOutcome.PatientDeclined, Now.AddDays(1)).IsSuccess.ShouldBeTrue();

        var events = IntegrationEventMapper.Map([.. @case.DequeueDomainEvents(), .. plan.DequeueDomainEvents()], plan);

        events.ShouldBe([new Published.CaseStatusChanged(@case.Id, Published.CaseStatus.Closed, Published.CaseStatus.Active, Now.AddDays(1))]);
        JsonSerializer.Serialize(events[0], events[0].GetType(), IntegrationEventJson.Options).ShouldNotContain("PatientDeclined");
    }

    [Fact]
    public void PuttingOnHold_PublishesTheStatusChange_WithoutTheReason()
    {
        var (@case, _) = OpenCase(dequeue: true);
        @case.PutOnHold(Value(Reason.Create("Synthetic hold reason")), Now.AddDays(1)).IsSuccess.ShouldBeTrue();

        var events = IntegrationEventMapper.Map(@case.DequeueDomainEvents());

        events.ShouldBe([new Published.CaseStatusChanged(@case.Id, Published.CaseStatus.OnHold, Published.CaseStatus.Active, Now.AddDays(1))]);
        JsonSerializer.Serialize(events[0], events[0].GetType(), IntegrationEventJson.Options).ShouldNotContain("Synthetic hold reason");
    }

    [Fact]
    public void CompletingFromATask_PublishesMilestoneCompleted_WithTheTaskId()
    {
        var (@case, plan) = OpenCase(dequeue: true);
        var milestone = plan.Milestones[0];
        var taskId = Guid.CreateVersion7();

        plan.CompleteMilestone(milestone.Id, Value(MilestoneSource.FromTask(taskId)), Now.AddDays(1)).Value.ShouldBeOfType<CompletionRecorded>();
        var events = IntegrationEventMapper.Map(plan.DequeueDomainEvents(), plan);

        events.ShouldBe([new Published.MilestoneCompleted(
            milestone.Id, plan.Id, @case.Id, milestone.Code, Published.MilestoneCompletionSource.Task, Now.AddDays(1), TaskId: taskId)]);
    }

    [Fact]
    public void CompletingFromAnAppointment_SetsTheAppointmentIdOnly_AndManualSetsNeither()
    {
        var (_, plan) = OpenCase(dequeue: true);
        var appointmentId = Guid.CreateVersion7();
        plan.CompleteMilestone(plan.Milestones[0].Id, Value(MilestoneSource.FromAppointment(appointmentId)), Now);
        plan.CompleteMilestone(plan.Milestones[1].Id, MilestoneSource.Manual, Now);

        var events = IntegrationEventMapper.Map(plan.DequeueDomainEvents(), plan).Cast<Published.MilestoneCompleted>().ToList();

        events[0].Source.ShouldBe(Published.MilestoneCompletionSource.Appointment);
        events[0].AppointmentId.ShouldBe(appointmentId);
        events[0].TaskId.ShouldBeNull();
        events[1].Source.ShouldBe(Published.MilestoneCompletionSource.Manual);
        events[1].TaskId.ShouldBeNull();
        events[1].AppointmentId.ShouldBeNull();
    }

    [Fact]
    public void Skipping_PublishesMilestoneSkipped_WithoutTheReason()
    {
        var (@case, plan) = OpenCase(dequeue: true);
        var milestone = plan.Milestones[0];
        plan.SkipMilestone(milestone.Id, Value(Reason.Create("Synthetic skip reason")), Now).IsSuccess.ShouldBeTrue();

        var events = IntegrationEventMapper.Map(plan.DequeueDomainEvents(), plan);

        events.ShouldBe([new Published.MilestoneSkipped(milestone.Id, plan.Id, @case.Id, milestone.Code, Now)]);
        JsonSerializer.Serialize(events[0], events[0].GetType(), IntegrationEventJson.Options).ShouldNotContain("Synthetic skip reason");
    }

    [Fact]
    public void TheScheduler_PublishesMilestoneMissed_ButNotMilestoneBecameDue()
    {
        var (@case, plan) = OpenCase(dequeue: true);
        var milestone = plan.Milestones[0];
        var dueAt = new DateTimeOffset(milestone.DueDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        plan.MarkMilestoneDue(milestone.Id, dueAt).IsSuccess.ShouldBeTrue();
        plan.MarkMilestoneMissed(milestone.Id, dueAt.AddDays(3)).IsSuccess.ShouldBeTrue();

        var events = IntegrationEventMapper.Map(plan.DequeueDomainEvents(), plan);

        events.ShouldBe([new Published.MilestoneMissed(milestone.Id, plan.Id, @case.Id, milestone.Code, milestone.DueDate, dueAt.AddDays(3))]);
    }

    [Fact]
    public void ThePlanCompleting_PublishesOnlyTheLastMilestoneEvent()
    {
        var (_, plan) = OpenCase(dequeue: true);
        foreach (var milestone in plan.Milestones)
        {
            plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, Now);
        }

        var domainEvents = plan.DequeueDomainEvents();
        domainEvents.ShouldContain(e => e is CarePlanCompleted);

        IntegrationEventMapper.Map(domainEvents, plan).ShouldAllBe(e => e is Published.MilestoneCompleted);
    }

    [Fact]
    public void Activation_WithoutItsPlan_Throws()
    {
        var (_, plan) = OpenCase();
        var events = plan.DequeueDomainEvents();

        Should.Throw<InvalidOperationException>(() => IntegrationEventMapper.Map(events));
    }

    [Fact]
    public void EveryDomainEnumValue_HasAContractValueOfTheSameName()
    {
        foreach (var status in Enum.GetValues<CaseStatus>())
        {
            IntegrationEventMapper.Map(status).ToString().ShouldBe(status.ToString());
        }

        foreach (var kind in Enum.GetValues<MilestoneKind>())
        {
            IntegrationEventMapper.Map(kind).ToString().ShouldBe(kind.ToString());
        }

        foreach (var source in Enum.GetValues<MilestoneSourceKind>())
        {
            IntegrationEventMapper.Map(source).ToString().ShouldBe(source.ToString());
        }

        Enum.GetNames<Published.CaseStatus>().ShouldBe(Enum.GetNames<CaseStatus>());
        Enum.GetNames<Published.MilestoneKind>().ShouldBe(Enum.GetNames<MilestoneKind>());
        Enum.GetNames<Published.MilestoneCompletionSource>().ShouldBe(Enum.GetNames<MilestoneSourceKind>());
    }

    private static (Case Case, CarePlan Plan) OpenCase(bool dequeue = false)
    {
        var opened = Value(CaseIntake.Open(
            Value(PatientRef.Create(PatientReference)),
            Value(DiagnosisCode.Create(Diagnosis)),
            Value(DischargeDate.Create(DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-1), Now)),
            Templates,
            Now));
        if (dequeue)
        {
            _ = opened.Case.DequeueDomainEvents();
            _ = opened.CarePlan.DequeueDomainEvents();
        }

        return (opened.Case, opened.CarePlan);
    }

    private static T Value<T>(Result<T> result)
        where T : notnull =>
        result.Value is T value ? value : throw new InvalidOperationException($"Expected a value, got {result.Error}.");
}
