using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Fhir.Validation;
using Coordination.Api.Tests.Features;
using Coordination.Api.Tests.Infrastructure;

namespace Coordination.Api.Tests.Fhir;

/// <summary>
/// The Task export over HTTP with the database (#115): <c>GET /fhir/r4/Task/{id}</c> and the search by the patient of a
/// case, its paging through the <c>next</c> link, and the 404.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class TaskFhirExportTests(CoordinationApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AnAssignedStartedTask_IsReadAsAnR4Task_OfThePatientOfItsCase()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var task = await TaskApi.CreateAsync(cora, TaskApi.NewTask(caseId, "high", DateTimeOffset.UtcNow.AddDays(1)));
        task = await TaskApi.AssignedAsync(cora, task, Personas.Cora);
        task = await TaskApi.ChangedAsync(cora, task, "start");
        using var omar = factory.CreateClient(Personas.Omar);

        using var response = await omar.GetAsync(new Uri($"/fhir/r4/Task/{task.Id}", UriKind.Relative), CancellationToken);

        var (resource, _) = await FhirHttp.ShouldBeResourceAsync(response, "Task");
        resource["id"]!.GetValue<string>().ShouldBe(task.Id.ToString());
        resource["status"]!.GetValue<string>().ShouldBe("in-progress");
        resource["intent"]!.GetValue<string>().ShouldBe("order");
        resource["priority"]!.GetValue<string>().ShouldBe("asap");
        resource["description"]!.GetValue<string>().ShouldBe("Call the patient");
        resource["owner"]!["identifier"]!["value"]!.GetValue<string>().ShouldBe(Personas.Cora.Subject);
        resource["executionPeriod"]!["start"].ShouldNotBeNull();
        FhirHttp.CaseOf(resource["for"]).ShouldBe(caseId);
    }

    [IntegrationFact]
    public async Task ACasesTasks_AreSearchedByItsPatient_PageByPage_ThroughTheNextLink()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var created = new List<Guid>();
        foreach (var priority in new[] { "low", "medium", "urgent" })
        {
            created.Add((await TaskApi.CreateAsync(cora, TaskApi.NewTask(caseId, priority))).Id);
        }

        await TaskApi.CreateAsync(cora, TaskApi.NewTask(Guid.CreateVersion7()));
        using var drLee = factory.CreateClient(Personas.DrLee);

        using var first = await drLee.GetAsync(FhirHttp.SearchUri("Task", caseId, "_count=2"), CancellationToken);
        var (page1, next, _) = await FhirHttp.ShouldBeSearchsetAsync(first, "Task");
        page1.Count.ShouldBe(2);
        next.ShouldNotBeNull();

        using var second = await drLee.GetAsync(next, CancellationToken);
        var (page2, last, _) = await FhirHttp.ShouldBeSearchsetAsync(second, "Task");
        page2.ShouldHaveSingleItem();
        last.ShouldBeNull();

        page1.Concat(page2).Select(task => Guid.Parse(task["id"]!.GetValue<string>())).ShouldBe(created, ignoreOrder: true);
        page1.Concat(page2).ShouldAllBe(task => FhirHttp.CaseOf(task["for"]) == caseId);
    }

    [IntegrationFact]
    public async Task ACaseWithoutTasks_IsAnEmptySearchset()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync(FhirHttp.SearchUri("Task", Guid.CreateVersion7()), CancellationToken);

        (await FhirHttp.ShouldBeSearchsetAsync(response, "Task")).Resources.ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AnUnknownTask_Is404_AsAnOperationOutcome()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync(new Uri($"/fhir/r4/Task/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken);

        await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [IntegrationFact]
    public async Task APageSizeAboveTheMaximum_Is400_OnCount()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync(FhirHttp.SearchUri("Task", Guid.CreateVersion7(), "_count=101"), CancellationToken);

        var outcome = await FhirHttp.ShouldBeOutcomeAsync(response, HttpStatusCode.BadRequest, "invalid");
        outcome["issue"]![0]!["expression"]![0]!.GetValue<string>().ShouldBe("_count");
    }
}
