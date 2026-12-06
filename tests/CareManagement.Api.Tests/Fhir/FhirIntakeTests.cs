using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Features.FhirIntake;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Tests.Features;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Http;
using Published = CareManagement.Contracts;
using Task = System.Threading.Tasks.Task;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// FHIR intake end to end (#114, ADR-022): a discharge Bundle posted to the running API on PostgreSQL opens an active case
/// through the same use case, transaction and outbox events as <c>POST /api/v1/cases</c>, and a refused Bundle stores
/// nothing. Every valid sample of <c>samples/fhir</c> is ingested here, moved to today's dates
/// (<see cref="FhirSamples.Recent"/>) and given a fresh patient reference.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class FhirIntakeTests(CareManagementApiFactory factory)
{
    /// <summary>The care-plan template each valid sample's primary diagnosis selects.</summary>
    private static readonly Dictionary<string, (string Diagnosis, string Template)> Expected = new(StringComparer.Ordinal)
    {
        ["copd-exacerbation-discharge.json"] = ("J44.1", "copd"),
        ["heart-failure-discharge.json"] = ("I50.9", "heart-failure"),
        ["pneumonia-discharge.json"] = ("J18.9", "general"),
        ["post-surgical-discharge.json"] = ("Z47.1", "post-surgical"),
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> InvalidCases => [.. FhirSamples.Invalid];

    [IntegrationTheory]
    [MemberData(nameof(FhirSamples.ValidCases), MemberType = typeof(FhirSamples))]
    public async Task AValidSample_IsIngested_AsAnActiveCaseWithItsCarePlan(string name)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();

        using var response = await PostAsync(client, "/fhir/r4/Bundle", FhirSamples.Recent(name, patientRef));

        var result = await ShouldBeTransactionResponseAsync(response, FhirSamples.Bundle(name).Entry.Count);
        var opened = (await FindCasesAsync(client, patientRef)).ShouldHaveSingleItem();
        var (diagnosis, template) = Expected[name];
        opened.PrimaryDiagnosis.ShouldBe(diagnosis);
        opened.Status.ShouldBe(CaseStatus.Active);
        opened.DischargeDate.ShouldBe(SampleDischarge(name).AddDays(CaseApi.Today.DayNumber - FhirSamples.AsOfDate.DayNumber));
        var (plan, _) = await CarePlanApi.ReadCurrentAsync(client, opened.Id);
        plan.Status.ShouldBe(CarePlanStatus.Active);
        plan.TemplateCode.ShouldBe(template);

        // The Encounter's entry names the case and its plan.
        result.Entry[1].Response!.Outcome.ShouldBeOfType<OperationOutcome>().Issue.ShouldHaveSingleItem().Diagnostics
            .ShouldBe($"Opened case {opened.Id}, discharged {opened.DischargeDate:yyyy-MM-dd}, with the active care plan {plan.Id} ({template} version 1).");
    }

    [IntegrationFact]
    public async Task TheTransactionInteraction_AtTheBase_IsTheSameIntake()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();

        using var response = await PostAsync(client, "/fhir/r4", FhirSamples.Recent("copd-exacerbation-discharge.json", patientRef));

        await ShouldBeTransactionResponseAsync(response, 4);
        (await FindCasesAsync(client, patientRef)).ShouldHaveSingleItem().PrimaryDiagnosis.ShouldBe("J44.1");
    }

    [IntegrationFact]
    public async Task Intake_PublishesTheSameEventsAsTheRestApi()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();

        var (response, session) = await factory.TrackAsync(() =>
            PostAsync(client, "/fhir/r4/Bundle", FhirSamples.Recent("heart-failure-discharge.json", patientRef)));
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var opened = (await FindCasesAsync(client, patientRef)).ShouldHaveSingleItem();
        var events = session.SentEvents().Where(sent => sent switch
        {
            Published.CaseOpened caseOpened => caseOpened.CaseId == opened.Id,
            Published.CaseStatusChanged changed => changed.CaseId == opened.Id,
            Published.CarePlanActivated activated => activated.CaseId == opened.Id,
            _ => false,
        });
        events.Select(sent => sent.GetType()).ShouldBe(
            [typeof(Published.CaseOpened), typeof(Published.CaseStatusChanged), typeof(Published.CarePlanActivated)], ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task ARetryWithTheSameIdempotencyKey_ReplaysTheResponse_AndOpensOneCase()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();
        var body = FhirSamples.Recent("pneumonia-discharge.json", patientRef);
        var key = Guid.NewGuid().ToString();

        using var first = await PostAsync(client, "/fhir/r4/Bundle", body, key);
        using var retry = await PostAsync(client, "/fhir/r4/Bundle", body, key);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK);
        retry.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        retry.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        (await retry.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        (await FindCasesAsync(client, patientRef)).ShouldHaveSingleItem();
    }

    [IntegrationFact]
    public async Task TheSameKeyForAnotherBundle_Gets422AsAnOutcome()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var key = Guid.NewGuid().ToString();

        using var first = await PostAsync(client, "/fhir/r4/Bundle", FhirSamples.Recent("pneumonia-discharge.json", CaseApi.NewPatientRef()), key);
        using var other = await PostAsync(client, "/fhir/r4/Bundle", FhirSamples.Recent("pneumonia-discharge.json", CaseApi.NewPatientRef()), key);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        other.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        other.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        FhirJson.Deserialize<OperationOutcome>(await other.Content.ReadAsStringAsync(CancellationToken))
            .Issue.ShouldHaveSingleItem().Code.ShouldBe(OperationOutcome.IssueType.Processing);
    }

    [IntegrationTheory]
    [MemberData(nameof(InvalidCases))]
    public async Task AnInvalidSample_IsRefused_AndStoresNothing(string name)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();

        using var response = await PostAsync(client, "/fhir/r4/Bundle", FhirSamples.Recent(name, patientRef));

        ((int)response.StatusCode).ShouldBeOneOf(StatusCodes.Status400BadRequest, StatusCodes.Status422UnprocessableEntity);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        FhirJson.Deserialize<OperationOutcome>(await response.Content.ReadAsStringAsync(CancellationToken)).Issue.ShouldNotBeEmpty();
        (await FindCasesAsync(client, patientRef)).ShouldBeEmpty();
    }

    private static DateOnly SampleDischarge(string name) =>
        DateOnly.Parse(FhirSamples.Bundle(name).Entry.Select(entry => entry.Resource).OfType<Encounter>().Single().Period!.End![..10], System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string body, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = FhirSamples.Content(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    private static async Task<Bundle> ShouldBeTransactionResponseAsync(HttpResponseMessage response, int entries)
    {
        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, raw);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(FhirConventions.MediaType);
        var bundle = FhirJson.Deserialize<Bundle>(raw);
        bundle.Type.ShouldBe(Bundle.BundleType.TransactionResponse);
        bundle.Entry.Count.ShouldBe(entries);
        bundle.Entry.ShouldAllBe(entry => entry.Response!.Status == IngestDischargeBundleHandler.CreatedStatus);
        return bundle;
    }

    private static async Task<IReadOnlyList<CaseListItem>> FindCasesAsync(HttpClient client, string patientRef)
    {
        var page = await client.GetFromJsonAsync<PagedResponse<CaseListItem>>(
            new Uri($"/api/v1/cases?patientRef={patientRef}", UriKind.Relative), CaseApi.Json, CancellationToken);
        return page.ShouldNotBeNull().Items;
    }
}
