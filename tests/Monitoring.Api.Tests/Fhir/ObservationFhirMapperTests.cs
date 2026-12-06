using CareBridge.BuildingBlocks.Fhir;
using CareBridge.Fhir.Validation;
using Hl7.Fhir.Model;
using Monitoring.Api.Features.FhirExport;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Fhir;

/// <summary>A reading as an R4 <c>Observation</c> (#115): every observation type and source, each valid R4.</summary>
public sealed class ObservationFhirMapperTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    public static TheoryData<string, ObservationSource> Readings()
    {
        var data = new TheoryData<string, ObservationSource>();
        foreach (var type in ObservationType.All)
        {
            data.Add(type.Code, ObservationSource.Device);
            data.Add(type.Code, ObservationSource.Manual);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    public void EveryObservationTypeAndSource_IsAValidR4Observation(string code, ObservationSource source)
    {
        var reading = Reading(code, source);

        var observation = ObservationFhirMapper.Map(reading);

        R4Validator.ShouldBeValidR4(observation);
        observation.Id.ShouldBe(reading.Id.ToString());
        observation.Status.ShouldBe(ObservationStatus.Final);
        observation.Code!.Coding[0].System.ShouldBe("http://loinc.org");
        observation.Code!.Coding[0].Code.ShouldBe(code);
        observation.Code!.Coding[0].Display.ShouldBe(reading.Display);
        var quantity = observation.Value.ShouldBeOfType<Quantity>();
        quantity.Value.ShouldBe(reading.Value);
        quantity.System.ShouldBe("http://unitsofmeasure.org");
        quantity.Code.ShouldBe(reading.Unit);
        observation.Subject!.Identifier!.Value.ShouldBe(CaseId.ToString());
        observation.Subject!.Identifier!.System.ShouldBe(FhirConventions.CaseSystem);
        observation.Method!.Coding.ShouldHaveSingleItem().Code.ShouldBe(source == ObservationSource.Device ? "device" : "manual");
        ((FhirDateTime)observation.Effective!).ToDateTimeOffset(TimeSpan.Zero).ShouldBe(reading.EffectiveAt);
        observation.Issued.ShouldBe(reading.RecordedAt);
    }

    [Theory]
    [InlineData("8867-4", "vital-signs")]
    [InlineData("8480-6", "vital-signs")]
    [InlineData("59408-5", "vital-signs")]
    [InlineData("8310-5", "vital-signs")]
    [InlineData("2339-0", "laboratory")]
    public void TheCategory_IsVitalSigns_ExceptBloodGlucose(string code, string category)
    {
        var observation = ObservationFhirMapper.Map(Reading(code, ObservationSource.Device));

        var coding = observation.Category.ShouldHaveSingleItem().Coding.ShouldHaveSingleItem();
        coding.System.ShouldBe("http://terminology.hl7.org/CodeSystem/observation-category");
        coding.Code.ShouldBe(category);
    }

    [Fact]
    public void PulseOximetry_AlsoCarriesTheArterialSaturationCode()
    {
        var observation = ObservationFhirMapper.Map(Reading("59408-5", ObservationSource.Device));

        observation.Code!.Coding.Select(coding => coding.Code).ShouldBe(["59408-5", "2708-6"]);
    }

    private static ObservationResponse Reading(string code, ObservationSource source)
    {
        var type = ObservationType.All.Single(type => type.Code == code);
        return new ObservationResponse(
            Guid.CreateVersion7(),
            CaseId,
            type.Code,
            type.Display,
            decimal.Round((type.Minimum + type.Maximum) / 2, 1),
            type.Unit,
            DateTimeOffset.Parse("2026-12-05T08:30:00Z", System.Globalization.CultureInfo.InvariantCulture),
            source,
            DateTimeOffset.Parse("2026-12-05T08:30:02.123Z", System.Globalization.CultureInfo.InvariantCulture));
    }
}
