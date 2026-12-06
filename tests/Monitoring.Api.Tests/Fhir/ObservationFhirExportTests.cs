using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Fhir.Validation;
using Monitoring.Api.Tests.Features;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Fhir;

/// <summary>
/// The Observation export over HTTP with the database (#115): <c>GET /fhir/r4/Observation/{id}</c> and the search by the
/// patient of a case, its paging through the <c>next</c> link, and the 404.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class ObservationFhirExportTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AReading_IsReadAsAnR4Observation_OfThePatientOfItsCase()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var reading = await ObservationApi.RecordAsync(cora, ObservationApi.Reading(caseId, 118m, code: "8480-6", unit: "mm[Hg]"));
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(new Uri($"/fhir/r4/Observation/{reading.Id}", UriKind.Relative), CancellationToken);

        var (observation, _) = await FhirHttp.ShouldBeResourceAsync(response, "Observation");
        observation["id"]!.GetValue<string>().ShouldBe(reading.Id.ToString());
        observation["code"]!["coding"]![0]!["code"]!.GetValue<string>().ShouldBe("8480-6");
        observation["valueQuantity"]!["value"]!.GetValue<decimal>().ShouldBe(118m);
        observation["valueQuantity"]!["code"]!.GetValue<string>().ShouldBe("mm[Hg]");
        FhirHttp.CaseOf(observation["subject"]).ShouldBe(caseId);
    }

    [IntegrationFact]
    public async Task ACasesReadings_AreSearchedByItsPatient_PageByPage_ThroughTheNextLink()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var recorded = new List<Guid>();
        for (var hours = 1; hours <= 3; hours++)
        {
            recorded.Add((await ObservationApi.RecordAsync(cora, ObservationApi.Reading(caseId, 70m + hours, now.AddHours(-hours)))).Id);
        }

        await ObservationApi.RecordAsync(cora, ObservationApi.Reading(Guid.CreateVersion7()));

        using var first = await cora.GetAsync(FhirHttp.SearchUri("Observation", caseId, "_count=2"), CancellationToken);
        var (page1, next, _) = await FhirHttp.ShouldBeSearchsetAsync(first, "Observation");
        page1.Count.ShouldBe(2);
        next.ShouldNotBeNull();

        using var second = await cora.GetAsync(next, CancellationToken);
        var (page2, last, _) = await FhirHttp.ShouldBeSearchsetAsync(second, "Observation");
        page2.ShouldHaveSingleItem();
        last.ShouldBeNull();

        page1.Concat(page2).Select(observation => Guid.Parse(observation["id"]!.GetValue<string>())).ShouldBe(recorded);
        page1.Concat(page2).ShouldAllBe(observation => FhirHttp.CaseOf(observation["subject"]) == caseId);
    }

    [IntegrationFact]
    public async Task ACaseWithoutReadings_IsAnEmptySearchset()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(FhirHttp.SearchUri("Observation", Guid.CreateVersion7()), CancellationToken);

        (await FhirHttp.ShouldBeSearchsetAsync(response, "Observation")).Resources.ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AnUnknownReading_Is404_AsAnOperationOutcome()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var response = await drLee.GetAsync(new Uri($"/fhir/r4/Observation/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [IntegrationFact]
    public async Task ACursorOfAnotherCase_Is400_OnTheCursor()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await ObservationApi.RecordAsync(cora, ObservationApi.Reading(caseId, 71m, DateTimeOffset.UtcNow.AddHours(-2)));
        await ObservationApi.RecordAsync(cora, ObservationApi.Reading(caseId, 72m, DateTimeOffset.UtcNow.AddHours(-1)));
        using var first = await cora.GetAsync(FhirHttp.SearchUri("Observation", caseId, "_count=1"), CancellationToken);
        var next = (await FhirHttp.ShouldBeSearchsetAsync(first, "Observation")).Next.ShouldNotBeNull();
        var cursor = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(next.OriginalString.Split('?')[1])["cursor"].ToString();

        using var response = await cora.GetAsync(FhirHttp.SearchUri("Observation", Guid.CreateVersion7(), $"cursor={Uri.EscapeDataString(cursor)}"), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "invalid");
        outcome["issue"]![0]!["expression"]![0]!.GetValue<string>().ShouldBe("cursor");
    }
}
