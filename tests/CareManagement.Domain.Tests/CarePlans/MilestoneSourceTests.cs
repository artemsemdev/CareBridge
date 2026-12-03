using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.CarePlans;

public sealed class MilestoneSourceTests
{
    private static readonly Guid ReferenceId = Guid.CreateVersion7(Synthetic.Now);

    [Fact]
    public void Manual_HasNoReference()
    {
        MilestoneSource.Manual.Kind.ShouldBe(MilestoneSourceKind.Manual);
        MilestoneSource.Manual.ReferenceId.ShouldBeNull();
    }

    [Fact]
    public void FromTask_RecordsTheTaskId()
    {
        var source = MilestoneSource.FromTask(ReferenceId).ShouldSucceed();

        source.Kind.ShouldBe(MilestoneSourceKind.Task);
        source.ReferenceId.ShouldBe(ReferenceId);
    }

    [Fact]
    public void FromAppointment_RecordsTheAppointmentId()
    {
        var source = MilestoneSource.FromAppointment(ReferenceId).ShouldSucceed();

        source.Kind.ShouldBe(MilestoneSourceKind.Appointment);
        source.ReferenceId.ShouldBe(ReferenceId);
    }

    [Fact]
    public void FromTask_WithEmptyId_ReturnsValidationFailed()
    {
        MilestoneSource.FromTask(Guid.Empty).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("taskId");
    }

    [Fact]
    public void FromAppointment_WithEmptyId_ReturnsValidationFailed()
    {
        MilestoneSource.FromAppointment(Guid.Empty).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("appointmentId");
    }
}
