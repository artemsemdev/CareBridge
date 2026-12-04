using System.Text.Json;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Observations;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// The mapping from domain events to integration events: which fields travel, and that the reading itself (its value and
/// unit) never reaches the payload as it is serialized on the wire. No Docker.
/// </summary>
public sealed class IntegrationEventMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ObservationRecorded_CarriesIdsCodeAndTimes()
    {
        var observation = Record(ObservationType.BloodGlucose, 187.5m);

        var published = IntegrationEventMapper.Map(observation.DequeueDomainEvents()).ShouldHaveSingleItem();

        published.ShouldBe(new Published.ObservationRecorded(observation.Id, observation.CaseId, "2339-0", observation.EffectiveAt, Now));
    }

    [Fact]
    public void ObservationRecorded_OnTheWire_HasNoValueOrUnit()
    {
        var observation = Record(ObservationType.BloodGlucose, 187.5m);

        var json = JsonSerializer.Serialize<object>(IntegrationEventMapper.Map(observation.DequeueDomainEvents()).Single(), Wire);

        JsonElement.Parse(json).EnumerateObject().Select(property => property.Name)
            .ShouldBe(["observationId", "caseId", "observationCode", "effectiveAt", "recordedAt"]);
        // The reading's own text, not just its digits: a random id or timestamp can contain "187", but never "187.5"
        // (ids have no dot, and a timestamp has at most two digits before one).
        json.ShouldNotContain("187.5");
        json.ShouldNotContain("mg/dL");
    }

    [Fact]
    public void Map_KeepsTheOrderOfABatch()
    {
        Observation[] batch = [Record(ObservationType.HeartRate, 70m), Record(ObservationType.OxygenSaturation, 95m), Record(ObservationType.BodyWeight, 80m)];

        var published = IntegrationEventMapper.Map(batch.SelectMany(observation => observation.DequeueDomainEvents()));

        published.Cast<Published.ObservationRecorded>().Select(sent => sent.ObservationId).ShouldBe(batch.Select(observation => observation.Id));
    }

    private static Observation Record(ObservationType type, decimal value)
    {
        var measurement = Measurement.Create(type, value, type.Unit).Value.ShouldBeOfType<Measurement>();
        var effectiveAt = EffectiveTime.Create(Now.AddMinutes(-20), Now).Value.ShouldBeOfType<EffectiveTime>();
        return Observation.Record(Guid.CreateVersion7(), measurement, effectiveAt, ObservationSource.Device, Now).Value.ShouldBeOfType<Observation>();
    }
}
