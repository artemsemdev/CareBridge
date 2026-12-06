using System.Globalization;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.Fhir.Validation;
using CareManagement.Api.Features.FhirExport;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;
using Hl7.Fhir.Model;
using CarePlan = Hl7.Fhir.Model.CarePlan;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>A care plan as an R4 <c>CarePlan</c> (#115): every plan status, milestone status, kind and source, each valid R4.</summary>
public sealed class CarePlanFhirMapperTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static readonly DateTimeOffset CreatedAt = DateTimeOffset.Parse("2026-12-01T09:00:00Z", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(CarePlanStatus.Draft, RequestStatus.Draft)]
    [InlineData(CarePlanStatus.Active, RequestStatus.Active)]
    [InlineData(CarePlanStatus.Completed, RequestStatus.Completed)]
    [InlineData(CarePlanStatus.Canceled, RequestStatus.Revoked)]
    public void EveryPlanStatus_IsAValidR4CarePlan(CarePlanStatus status, RequestStatus expected)
    {
        var plan = Plan(status);

        var resource = CarePlanFhirMapper.Map(plan);

        R4Validator.ShouldBeValidR4(resource);
        resource.Id.ShouldBe(plan.Id.ToString());
        resource.Status.ShouldBe(expected);
        resource.Intent.ShouldBe(CarePlan.CarePlanIntent.Plan);
        resource.InstantiatesUri.ShouldBe(["https://carebridge.example/fhir/care-plan-template/heart-failure/2"]);
        resource.Subject.Type.ShouldBe("Patient");
        resource.Subject.Identifier!.System.ShouldBe(FhirConventions.CaseSystem);
        resource.Subject.Identifier!.Value.ShouldBe(CaseId.ToString());
        resource.CreatedElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(CreatedAt);
        resource.Activity.Count.ShouldBe(plan.Milestones.Count);
    }

    [Fact]
    public void ADraftPlan_HasNoPeriod_AndACanceledOne_ItsReasonAsANote()
    {
        CarePlanFhirMapper.Map(Plan(CarePlanStatus.Draft)).Period.ShouldBeNull();

        var canceled = CarePlanFhirMapper.Map(Plan(CarePlanStatus.Canceled));

        canceled.Period!.StartElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(CreatedAt.AddMinutes(1));
        canceled.Period!.EndElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(CreatedAt.AddDays(3));
        canceled.Note.ShouldHaveSingleItem().Text.ShouldBe("Canceled: Patient readmitted.");
    }

    [Theory]
    [InlineData(MilestoneStatus.Pending, CarePlan.CarePlanActivityStatus.Scheduled)]
    [InlineData(MilestoneStatus.Due, CarePlan.CarePlanActivityStatus.NotStarted)]
    [InlineData(MilestoneStatus.Completed, CarePlan.CarePlanActivityStatus.Completed)]
    [InlineData(MilestoneStatus.Skipped, CarePlan.CarePlanActivityStatus.Cancelled)]
    [InlineData(MilestoneStatus.Missed, CarePlan.CarePlanActivityStatus.Stopped)]
    public void EveryMilestoneStatus_IsAnActivityStatus_WithCareBridgesOwnAsTheReason(MilestoneStatus status, CarePlan.CarePlanActivityStatus expected)
    {
        var activity = CarePlanFhirMapper.Map(Plan(CarePlanStatus.Active)).Activity
            .First(activity => activity.Detail!.StatusReason!.Coding[0].Code == CarePlanFhirMapper.CodeOf(status));

        activity.Detail!.Status.ShouldBe(expected);
        activity.Detail!.StatusReason!.Coding[0].System.ShouldBe(CarePlanFhirMapper.MilestoneStatusSystem);
    }

    [Fact]
    public void AMilestone_IsAnActivity_WithItsCodeDueDateKindAndWhatCompletedIt()
    {
        var plan = Plan(CarePlanStatus.Active);

        var activities = CarePlanFhirMapper.Map(plan).Activity;

        var call = activities[0].Detail!;
        call.Code!.Coding.ShouldHaveSingleItem().System.ShouldBe(CarePlanFhirMapper.MilestoneSystem);
        call.Code!.Coding[0].Code.ShouldBe("follow-up-call-48h");
        call.Code!.Coding[0].Display.ShouldBe("Follow-up call within 48 hours");
        call.Kind.ShouldBe(CarePlan.CarePlanActivityKind.Task);
        ((Timing)call.Scheduled!).EventElement.ShouldHaveSingleItem().Value.ShouldBe("2026-12-03");

        var byTask = activities.Single(activity => activity.Detail!.Code!.Coding[0].Code == "completed-by-task");
        byTask.OutcomeReference.ShouldHaveSingleItem().Reference.ShouldBe($"Task/{plan.Milestones.Single(m => m.Code == "completed-by-task").CompletedBy!.ReferenceId}");

        var byAppointment = activities.Single(activity => activity.Detail!.Code!.Coding[0].Code == "completed-by-appointment");
        byAppointment.Detail!.Kind.ShouldBe(CarePlan.CarePlanActivityKind.Appointment);
        var appointment = byAppointment.OutcomeReference.ShouldHaveSingleItem();
        appointment.Type.ShouldBe("Appointment");
        appointment.Identifier!.System.ShouldBe(CarePlanFhirMapper.AppointmentSystem);

        activities.Single(activity => activity.Detail!.Code!.Coding[0].Code == "completed-manually").OutcomeReference.ShouldBeEmpty();
        activities.Single(activity => activity.Detail!.Code!.Coding[0].Code == "skipped").Detail!.StatusReason!.Text
            .ShouldBe("Skipped: Patient declined.");
    }

    private static CarePlanResponse Plan(CarePlanStatus status)
    {
        var milestones = new List<MilestoneResponse>
        {
            Milestone("follow-up-call-48h", "Follow-up call within 48 hours", MilestoneKind.PhoneCall, MilestoneStatus.Pending),
            Milestone("due", "Due", MilestoneKind.PhoneCall, MilestoneStatus.Due),
            Milestone("completed-by-task", "Completed by a task", MilestoneKind.PhoneCall, MilestoneStatus.Completed, new(MilestoneSourceKind.Task, Guid.CreateVersion7())),
            Milestone("completed-by-appointment", "Completed by an appointment", MilestoneKind.Appointment, MilestoneStatus.Completed, new(MilestoneSourceKind.Appointment, Guid.CreateVersion7())),
            Milestone("completed-manually", "Completed by hand", MilestoneKind.PhoneCall, MilestoneStatus.Completed, new(MilestoneSourceKind.Manual, null)),
            Milestone("skipped", "Skipped", MilestoneKind.Appointment, MilestoneStatus.Skipped, skipReason: "Patient declined."),
            Milestone("missed", "Missed", MilestoneKind.Appointment, MilestoneStatus.Missed),
        };
        foreach (var kind in Enum.GetValues<MilestoneKind>())
        {
            milestones.Add(Milestone($"kind-{kind.ToString().ToLowerInvariant()}", $"A milestone of kind {kind}", kind, MilestoneStatus.Pending));
        }

        return new CarePlanResponse(
            Guid.CreateVersion7(),
            CaseId,
            "heart-failure",
            2,
            status,
            CreatedAt,
            status == CarePlanStatus.Draft ? null : CreatedAt.AddMinutes(1),
            status is CarePlanStatus.Completed or CarePlanStatus.Canceled ? CreatedAt.AddDays(3) : null,
            status == CarePlanStatus.Canceled ? "Patient readmitted." : null,
            new CarePlanProgress(milestones.Count, 0, 0, 0, 0, 0),
            milestones);
    }

    private static MilestoneResponse Milestone(
        string code,
        string title,
        MilestoneKind kind,
        MilestoneStatus status,
        MilestoneSourceResponse? completedBy = null,
        string? skipReason = null) => new(
            Guid.CreateVersion7(),
            code,
            title,
            kind,
            new DateOnly(2026, 12, 3),
            status,
            status == MilestoneStatus.Pending ? null : CreatedAt.AddDays(2),
            status is MilestoneStatus.Completed or MilestoneStatus.Skipped or MilestoneStatus.Missed ? CreatedAt.AddDays(2).AddHours(3) : null,
            completedBy,
            skipReason);
}
