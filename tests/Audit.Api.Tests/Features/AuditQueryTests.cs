using System.Net;
using System.Text.Json;
using Audit.Api.Features.ExportAuditRecords;
using Audit.Api.Features.VerifyAuditChain;
using Audit.Api.Tests.Infrastructure;
using Audit.Domain.Chain;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using AlertRaised = Monitoring.Contracts.AlertRaised;
using CaseOpened = CareManagement.Contracts.CaseOpened;
using TaskCompleted = Coordination.Contracts.TaskCompleted;

namespace Audit.Api.Tests.Features;

/// <summary>
/// The read side through the real host: the list with its filters and cursor, one record with its payload, the chain's
/// verification and the CSV export of a case's trail, as Ava (audit.read, audit.verify, audit.export).
/// </summary>
[Collection(AuditApiTestGroup.Name)]
public sealed class AuditQueryTests(AuditApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_FiltersByCaseActorEventTypeAndOccurrence_CombinedWithAnd()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        var actor = Guid.CreateVersion7();
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<CaseOpened>(caseId));
        var raised = SyntheticEvents.Create<AlertRaised>(caseId);
        await AuditApi.InvokeAsync(factory, raised);
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<TaskCompleted>(caseId, actor));

        (await AuditApi.OfCaseAsync(ava, caseId)).Select(record => record.EventType).ShouldBe(
            ["carebridge.coordination.task-completed", "carebridge.monitoring.alert-raised", "carebridge.care-management.case-opened"],
            "newest first");
        (await AuditApi.ListAsync(ava, $"caseId={caseId}&eventType=carebridge.monitoring.alert-raised")).Items
            .ShouldHaveSingleItem().Source.ShouldBe("monitoring");
        (await AuditApi.ListAsync(ava, $"subjectType=alert&subjectId={raised.AlertId}")).Items
            .ShouldHaveSingleItem().CaseId.ShouldBe(caseId);
        (await AuditApi.ListAsync(ava, $"caseId={caseId}&subjectType=case")).Items
            .ShouldHaveSingleItem().EventType.ShouldBe("carebridge.care-management.case-opened");
        (await AuditApi.ListAsync(ava, $"caseId={caseId}&actorId={actor}")).Items
            .ShouldHaveSingleItem().EventType.ShouldBe("carebridge.coordination.task-completed");

        // The events occurred when the in-process envelope was sent: now, give or take the test's run time.
        var now = DateTimeOffset.UtcNow;
        (await AuditApi.ListAsync(ava, $"caseId={caseId}&from={Query(now.AddHours(-1))}&to={Query(now.AddHours(1))}")).Items.Count.ShouldBe(3);
        (await AuditApi.ListAsync(ava, $"caseId={caseId}&to={Query(now.AddHours(-1))}")).Items.ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task List_PagesFollowTheCursor_UntilTheLastPageHasNone()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        for (var index = 0; index < 5; index++)
        {
            await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<AlertRaised>(caseId));
        }

        var first = await AuditApi.ListAsync(ava, $"caseId={caseId}&pageSize=2");
        var second = await AuditApi.ListAsync(ava, $"caseId={caseId}&pageSize=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        var third = await AuditApi.ListAsync(ava, $"caseId={caseId}&pageSize=2&cursor={Uri.EscapeDataString(second.NextCursor!)}");

        first.Items.Count.ShouldBe(2);
        first.HasMore.ShouldBeTrue();
        second.Items.Count.ShouldBe(2);
        second.HasMore.ShouldBeTrue();
        third.Items.ShouldHaveSingleItem();
        third.HasMore.ShouldBeFalse();
        third.NextCursor.ShouldBeNull();
        var sequences = first.Items.Concat(second.Items).Concat(third.Items).Select(record => record.Sequence).ToList();
        sequences.ShouldBe(sequences.OrderDescending().ToList(), "events that occurred one after the other, newest first");
        sequences.Distinct().Count().ShouldBe(5);
    }

    [IntegrationTheory]
    [InlineData("caseId=00000000-0000-0000-0000-000000000000", "caseId")]
    [InlineData("actorId=00000000-0000-0000-0000-000000000000", "actorId")]
    [InlineData("eventType=CaseCreated", "eventType")]
    [InlineData("from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z", "from")]
    [InlineData("subjectType=Alert", "subjectType")]
    [InlineData("subjectId=00000000-0000-0000-0000-000000000000", "subjectId")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    public async Task List_InvalidFilter_Returns400NamingTheParameter(string query, string parameter)
    {
        using var ava = factory.CreateClient(Personas.Ava);

        using var response = await ava.GetAsync($"/api/v1/audit-records?{query}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        problem.RootElement.GetProperty("errors").TryGetProperty(parameter, out _).ShouldBeTrue(problem.RootElement.ToString());
    }

    [IntegrationFact]
    public async Task Get_ReturnsThePayloadAndTheHashes_And404ForAnUnknownId()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        var raised = SyntheticEvents.Create<AlertRaised>(caseId);
        await AuditApi.InvokeAsync(factory, raised);
        var summary = (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem();

        var record = await AuditApi.GetAsync(ava, summary.Id);
        using var unknown = await ava.GetAsync($"/api/v1/audit-records/{Guid.CreateVersion7()}", CancellationToken);

        record.Payload.GetProperty("alertId").GetGuid().ShouldBe(raised.AlertId);
        record.SubjectType.ShouldBe("alert");
        record.SubjectId.ShouldBe(raised.AlertId);
        record.HashVersion.ShouldBe(AuditRecordHash.Version);
        record.Hash.ShouldMatch("^[0-9a-f]{64}$");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task Verify_AfterAppends_IsIntactUpToTheNewestRecord()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<CaseOpened>(caseId));
        var newest = await AuditApi.GetAsync(ava, (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem().Id);

        var verification = await AuditApi.VerifyAsync(ava);

        verification.Status.ShouldBe(ChainVerificationStatus.Intact);
        verification.BrokenAt.ShouldBeNull();
        verification.RecordCount.ShouldBeGreaterThanOrEqualTo(newest.Sequence);
        verification.LastSequence.ShouldBeGreaterThanOrEqualTo(newest.Sequence);
        if (verification.LastSequence == newest.Sequence)
        {
            verification.LastHash.ShouldBe(newest.Hash);
        }
    }

    [IntegrationFact]
    public async Task Export_ReturnsTheCaseTrailAsCsv_InSequenceOrder()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        var otherCase = Guid.CreateVersion7();
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<CaseOpened>(caseId));
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<AlertRaised>(otherCase));
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<AlertRaised>(caseId));

        using var response = await ava.GetAsync($"/api/v1/audit-records:export?caseId={caseId}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(ExportAuditRecordsEndpoint.CsvMediaType);
        response.Content.Headers.ContentDisposition!.FileNameStar.ShouldBe(ExportAuditRecordsEndpoint.FileName(caseId));
        var lines = (await response.Content.ReadAsStringAsync(CancellationToken)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].ShouldBe(string.Join(',', AuditCsv.Columns));
        lines.Length.ShouldBe(3);
        lines[1].ShouldContain("carebridge.care-management.case-opened");
        lines[2].ShouldContain("carebridge.monitoring.alert-raised");
        lines.Skip(1).ShouldAllBe(line => line.Contains(caseId.ToString()) && !line.Contains(otherCase.ToString()));
    }

    [IntegrationTheory]
    [InlineData("")]
    [InlineData("?caseId=00000000-0000-0000-0000-000000000000")]
    public async Task Export_WithoutACase_Returns400(string query)
    {
        using var ava = factory.CreateClient(Personas.Ava);

        using var response = await ava.GetAsync($"/api/v1/audit-records:export{query}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static string Query(DateTimeOffset instant) => Uri.EscapeDataString(instant.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
}
