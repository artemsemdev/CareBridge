using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;
using static Monitoring.Domain.Tests.Support.Synthetic;

namespace Monitoring.Domain.Tests.Observations;

/// <summary>The observation aggregate: recording a reading and the event it raises.</summary>
public sealed class ObservationTests
{
    [Fact]
    public void Record_ValidReading_HoldsItAndRaisesObservationRecorded()
    {
        var observation = Observation.Record(CaseId, HeartRate72, AnHourAgo, ObservationSource.Device, Now).ShouldSucceed();

        observation.Id.ShouldNotBe(Guid.Empty);
        observation.Id.Version.ShouldBe(7, "ids are time-ordered");
        observation.CaseId.ShouldBe(CaseId);
        observation.Type.ShouldBe(ObservationType.HeartRate);
        observation.Value.ShouldBe(72m);
        observation.Unit.ShouldBe("/min");
        observation.EffectiveAt.ShouldBe(Now.AddHours(-1));
        observation.Source.ShouldBe(ObservationSource.Device);
        observation.RecordedAt.ShouldBe(Now);
        observation.DequeueDomainEvents().ShouldBe([new ObservationRecorded(observation.Id, CaseId, "8867-4", Now.AddHours(-1), Now)]);
        observation.DomainEvents.ShouldBeEmpty("dequeuing forgets the events");
    }

    [Fact]
    public void Record_TwiceWithTheSameInput_GivesTwoObservations() =>
        Observation.Record(CaseId, HeartRate72, AnHourAgo, ObservationSource.Manual, Now).ShouldSucceed().Id
            .ShouldNotBe(Observation.Record(CaseId, HeartRate72, AnHourAgo, ObservationSource.Manual, Now).ShouldSucceed().Id);

    [Fact]
    public void Record_EmptyCaseId_ReturnsValidationFailedOnCaseId() =>
        Observation.Record(Guid.Empty, HeartRate72, AnHourAgo, ObservationSource.Manual, Now).ShouldFailOn("caseId");

    [Fact]
    public void Record_UndefinedSource_ReturnsValidationFailedOnSource() =>
        Observation.Record(CaseId, HeartRate72, AnHourAgo, (ObservationSource)42, Now).ShouldFailOn("source");

    [Fact]
    public void Record_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => Observation.Record(CaseId, null!, AnHourAgo, ObservationSource.Manual, Now));
        Should.Throw<ArgumentNullException>(() => Observation.Record(CaseId, HeartRate72, null!, ObservationSource.Manual, Now));
        Should.Throw<ArgumentNullException>(() => Measurement.Create(null!, 72m, "/min"));
    }
}
