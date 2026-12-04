using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Audit.Api.Features.VerifyAuditChain;
using Audit.Api.Tests.Infrastructure;
using Audit.Domain.Chain;
using Audit.Domain.Records;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Contracts;
using Coordination.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Contracts;
using Npgsql;

namespace Audit.Integration.Tests.Chain;

/// <summary>
/// The hash chain detects what the database cannot prevent: someone with the owner's rights (a DBA, the migrator's
/// identity, an attacker holding them) changes, removes or forges a record, and the verification endpoint reports the
/// first broken link. Each test breaks a log of its own, served by an API host of its own.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class TamperDetectionTests(AuditIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Verify_UntouchedLog_IsIntact()
    {
        await using var api = await ApiWithFiveRecordsAsync("tamper_none");

        var result = await VerifyAsync(api);

        result.Status.ShouldBe(ChainVerificationStatus.Intact);
        result.RecordCount.ShouldBe(5);
        result.LastSequence.ShouldBe(5);
        result.BrokenAt.ShouldBeNull();
    }

    [IntegrationTheory]
    [InlineData("UPDATE audit_records SET payload = jsonb_set(payload, '{caseId}', to_jsonb(gen_random_uuid()::text)) WHERE sequence = 3", 3, ChainBreak.HashMismatch)]
    [InlineData("UPDATE audit_records SET occurred_at = occurred_at - interval '1 day' WHERE sequence = 2", 2, ChainBreak.HashMismatch)]
    [InlineData("UPDATE audit_records SET actor_user_id = gen_random_uuid() WHERE sequence = 4", 4, ChainBreak.HashMismatch)]
    [InlineData("DELETE FROM audit_records WHERE sequence = 3", 3, ChainBreak.SequenceGap)]
    [InlineData("UPDATE audit_records SET hash = repeat('a', 64) WHERE sequence = 2", 2, ChainBreak.HashMismatch)]
    [InlineData("UPDATE audit_records SET hash_version = 99 WHERE sequence = 5", 5, ChainBreak.UnknownHashVersion)]
    public async Task Verify_AfterTheOwnerAlteredTheLog_PointsAtTheBrokenLink(string tampering, long brokenAt, ChainBreak reason)
    {
        await using var api = await ApiWithFiveRecordsAsync("tamper");

        (await api.Database.ExecuteAsOwnerAsync(tampering, CancellationToken)).ShouldBe(1, "the owner can change what the API cannot");
        var result = await VerifyAsync(api);

        result.Status.ShouldBe(ChainVerificationStatus.Broken);
        var broken = result.BrokenAt.ShouldNotBeNull();
        broken.Sequence.ShouldBe(brokenAt);
        broken.Reason.ShouldBe(reason);
        broken.Explanation.ShouldNotBeNullOrWhiteSpace();
    }

    [IntegrationFact]
    public async Task Verify_RecordForgedWithARecomputedHash_BreaksTheNextLink()
    {
        // A careful forger rewrites record 2 and recomputes its hash, so record 2 verifies on its own; record 3 still
        // links to the original hash.
        await using var api = await ApiWithFiveRecordsAsync("tamper_forged");
        AuditRecord original;
        await using (var db = api.Database.OpenOwnerContext())
        {
            original = await db.AuditRecords.AsNoTracking().SingleAsync(record => record.Sequence == 2, CancellationToken);
        }

        var forged = original.AlteredCopy(values => values.Payload = """{"forged":true}""");
        await using (var connection = await api.Database.Owner.OpenConnectionAsync(CancellationToken))
        await using (var update = new NpgsqlCommand("UPDATE audit_records SET payload = @payload::jsonb, hash = @hash WHERE sequence = 2", connection))
        {
            update.Parameters.AddWithValue("payload", forged.Payload);
            update.Parameters.AddWithValue("hash", AuditRecordHash.Compute(forged));
            (await update.ExecuteNonQueryAsync(CancellationToken)).ShouldBe(1);
        }

        var result = await VerifyAsync(api);

        result.Status.ShouldBe(ChainVerificationStatus.Broken);
        var broken = result.BrokenAt.ShouldNotBeNull();
        broken.Sequence.ShouldBe(3);
        broken.Reason.ShouldBe(ChainBreak.PreviousHashMismatch);
    }

    [IntegrationFact]
    public async Task Verify_TailTruncation_IsVisibleOnlyAgainstAnAnchor()
    {
        // Deleting the newest records leaves a shorter chain that is intact on its own: the verification reports the last
        // sequence and hash, so an anchor kept elsewhere (an earlier verification) shows the loss (audit-log.md, section 5).
        await using var api = await ApiWithFiveRecordsAsync("tamper_tail");
        var anchor = await VerifyAsync(api);

        await api.Database.ExecuteAsOwnerAsync("DELETE FROM audit_records WHERE sequence > 3", CancellationToken);
        var result = await VerifyAsync(api);

        result.Status.ShouldBe(ChainVerificationStatus.Intact);
        result.LastSequence.ShouldBe(3);
        result.LastSequence.ShouldBeLessThan(anchor.LastSequence, "the anchor shows that records 4 and 5 are gone");
    }

    private static async Task<VerifyAuditChainResponse> VerifyAsync(TamperedApi api)
    {
        using var ava = api.Host.CreateClient(Personas.Ava);
        using var response = await ava.GetAsync("/api/v1/audit-records:verify", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a broken chain is a result, not an error");
        return (await response.Content.ReadFromJsonAsync<VerifyAuditChainResponse>(Json, CancellationToken)).ShouldNotBeNull();
    }

    private async Task<TamperedApi> ApiWithFiveRecordsAsync(string prefix)
    {
        var database = await fixture.CreateAuditDatabaseAsync(prefix);
        var caseId = Guid.CreateVersion7();
        var host = new StandaloneAuditApi(database, fixture.Tokens);
        await ChainWriter.AppendAsync(
            database,
            host.Services.GetRequiredService<TimeProvider>(),
            SyntheticEvents.Create<CaseOpened>(caseId),
            SyntheticEvents.Create<AlertRaised>(caseId),
            SyntheticEvents.Create<TaskCreated>(caseId),
            SyntheticEvents.Create<TaskCompleted>(caseId, Guid.CreateVersion7()),
            SyntheticEvents.Create<AppointmentBooked>(caseId));
        return new TamperedApi(database, host);
    }

    private sealed record TamperedApi(AuditDatabase Database, StandaloneAuditApi Host) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
