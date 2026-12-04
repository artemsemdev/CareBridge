using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audit.Api.Tests.Infrastructure;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Contracts;
using Coordination.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Audit.Integration.Tests.Chain;

/// <summary>
/// The log outlives the API: a fresh host on the same database serves every record the previous one audited, finds the
/// chain intact, and links its first record to the last one of the previous host.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class RestartTests(AuditIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task FreshHost_OnTheSameDatabase_KeepsTheRecordsAndExtendsTheChain()
    {
        var database = await fixture.CreateAuditDatabaseAsync("restart");
        var caseId = Guid.CreateVersion7();

        await using (var first = new StandaloneAuditApi(database, fixture.Tokens))
        {
            await first.AuditAsync(
                SyntheticEvents.Create<CaseOpened>(caseId),
                SyntheticEvents.Create<TaskCreated>(caseId),
                SyntheticEvents.Create<TaskCompleted>(caseId, Guid.CreateVersion7()));
        }

        await using var second = new StandaloneAuditApi(database, fixture.Tokens);
        using var ava = second.CreateClient(Personas.Ava);

        var listed = await ReadAsync(await ava.GetAsync($"/api/v1/audit-records?caseId={caseId}", CancellationToken));
        listed.GetProperty("items").GetArrayLength().ShouldBe(3, "the records of the previous host");
        var verified = await ReadAsync(await ava.GetAsync("/api/v1/audit-records:verify", CancellationToken));
        verified.GetProperty("status").GetString().ShouldBe("intact");
        verified.GetProperty("recordCount").GetInt64().ShouldBe(3);
        var lastHash = verified.GetProperty("lastHash").GetString();

        await second.AuditAsync(SyntheticEvents.Create<CaseStatusChanged>(caseId));

        await using var db = database.OpenRuntimeContext();
        var next = await db.AuditRecords.AsNoTracking().SingleAsync(record => record.Sequence == 4, CancellationToken);
        next.PreviousHash.ShouldBe(lastHash, "the new host's first record links to the last record of the previous one");
        var after = await ReadAsync(await ava.GetAsync("/api/v1/audit-records:verify", CancellationToken));
        after.GetProperty("status").GetString().ShouldBe("intact");
        after.GetProperty("recordCount").GetInt64().ShouldBe(4);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);
        }
    }
}
