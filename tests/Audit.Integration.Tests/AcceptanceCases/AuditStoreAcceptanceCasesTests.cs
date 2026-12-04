using System.Text.Json;
using Audit.Domain.Chain;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.Extensions.DependencyInjection;

namespace Audit.Integration.Tests.AcceptanceCases;

/// <summary>A case of <c>audit/in-memory-audit-store</c>.</summary>
public sealed class AuditStoreCase : AcceptanceCase
{
    public JsonElement Given { get; set; }

    public JsonElement When { get; set; }

    public JsonElement Then { get; set; }
}

/// <summary>
/// The 18 legacy <c>InMemoryAuditStore</c> tests (test strategy §9), ported as the catalog
/// <c>audit/in-memory-audit-store</c> and run as written against the append-only PostgreSQL store, each case on a
/// database of its own (<see cref="AcceptanceStore"/>). The two superseded cases (a page size the legacy store clamped)
/// check what replaced them: the paginator rejects the page size, which the API answers with a validation problem.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class AuditStoreAcceptanceCasesTests(AuditIntegrationFixture fixture)
{
    public const string Catalog = "audit/in-memory-audit-store";

    public static TheoryData<CatalogCase<AuditStoreCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<AuditStoreCase>(Catalog, includeSuperseded: true);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Catalog_HoldsTheEighteenLegacyTests() =>
        Cases.Count.ShouldBe(18);

    [IntegrationTheory]
    [MemberData(nameof(Cases))]
    public async Task StoreCase_HoldsForTheAppendOnlyStore(CatalogCase<AuditStoreCase> testCase)
    {
        try
        {
            await RunAsync(testCase.Case);
        }
        finally
        {
            // Each case has a database of its own: release its pooled connections, or the server runs out of slots.
            Npgsql.NpgsqlConnection.ClearAllPools();
        }
    }

    private async Task RunAsync(AuditStoreCase @case)
    {
        var store = AcceptanceStore.Create(
            await fixture.CreateAuditDatabaseAsync("store_" + @case.Id.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant()),
            fixture.Services.GetRequiredService<TimeProvider>(),
            fixture.Services.GetRequiredService<CursorPaginator>());

        foreach (var record in @case.Given.GetProperty("records").EnumerateArray())
        {
            await store.AppendAsync(record);
        }

        var then = @case.Then;
        switch (@case.When.GetProperty("operation").GetString())
        {
            case "append":
                await AppendThenLookUpAsync(store, @case.When, then);
                break;
            case "getById":
                (await store.GetByIdAsync(@case.When.GetProperty("id").GetString()!)).ShouldBe(Ref(then, "returns"));
                break;
            case "getByEventId":
                (await store.GetByEventIdAsync(@case.When.GetProperty("eventId").GetString()!)).ShouldBe(Ref(then, "returns"));
                break;
            case "query" when @case.Status == AcceptanceCaseStatus.Superseded:
                (await Should.ThrowAsync<InvalidPageRequestException>(() => store.QueryAsync(@case.When.GetProperty("filter"))))
                    .Message.ShouldContain("page size");
                break;
            case "query":
                await QueryAsync(store, @case.When.GetProperty("filter"), then);
                break;
            case "queryPages":
                await QueryPagesAsync(store, @case.When.GetProperty("filter"), then.GetProperty("pages"));
                break;
            case "concurrentAppends":
                await ConcurrentAppendsAsync(store, @case.When.GetProperty("count").GetInt32(), queries: 0, then);
                break;
            case "concurrentAppendsAndQueries":
                await ConcurrentAppendsAsync(store, @case.When.GetProperty("appends").GetInt32(), @case.When.GetProperty("queries").GetInt32(), then);
                break;
            case var operation:
                throw new InvalidOperationException($"{@case.Id}: unknown operation '{operation}'.");
        }
    }

    /// <summary>The status of an intact chain; fails with the break otherwise.</summary>
    internal static ChainIntact Intact(ChainStatus status) => status switch
    {
        ChainIntact intact => intact,
        ChainBroken broken => throw new ShouldAssertException($"The chain is broken at {broken.Sequence}: {broken.Explanation}"),
    };

    private static string? Ref(JsonElement then, string name) =>
        then.GetProperty(name).ValueKind == JsonValueKind.Null ? null : then.GetProperty(name).GetString();

    private static async Task AppendThenLookUpAsync(AcceptanceStore store, JsonElement when, JsonElement then)
    {
        foreach (var record in when.GetProperty("records").EnumerateArray())
        {
            await store.AppendAsync(record);
        }

        if (then.TryGetProperty("getById", out var byId))
        {
            foreach (var lookup in byId.EnumerateArray())
            {
                (await store.GetByIdAsync(lookup.GetProperty("id").GetString()!)).ShouldBe(Ref(lookup, "returns"));
            }
        }

        if (then.TryGetProperty("getByEventId", out var byEventId))
        {
            foreach (var lookup in byEventId.EnumerateArray())
            {
                (await store.GetByEventIdAsync(lookup.GetProperty("eventId").GetString()!)).ShouldBe(Ref(lookup, "returns"));
            }
        }

        Intact(await store.VerifyAsync());
    }

    private static async Task QueryAsync(AcceptanceStore store, JsonElement filter, JsonElement then)
    {
        var (page, refs) = await store.QueryAsync(filter);
        await ShouldBePageAsync(store, filter, page, refs, then);
    }

    private static async Task QueryPagesAsync(AcceptanceStore store, JsonElement filter, JsonElement pages)
    {
        string? cursor = null;
        foreach (var expected in pages.EnumerateArray())
        {
            var (page, refs) = await store.QueryAsync(filter, cursor);
            await ShouldBePageAsync(store, filter, page, refs, expected);
            cursor = page.NextCursor;
        }

        cursor.ShouldBeNull("the last page has no cursor");
    }

    private static async Task ShouldBePageAsync(
        AcceptanceStore store,
        JsonElement filter,
        PagedResponse<Audit.Api.Features.Shared.AuditRecordSummary> page,
        IReadOnlyList<string?> refs,
        JsonElement then)
    {
        if (then.TryGetProperty("items", out var items))
        {
            var expected = items.EnumerateArray().Select(item => item.GetString()).ToList();
            var anyOrder = then.TryGetProperty("order", out var order) && order.GetString() == "any";
            refs.ShouldBe(expected, ignoreOrder: anyOrder);
        }

        if (then.TryGetProperty("itemCount", out var itemCount))
        {
            page.Items.Count.ShouldBe(itemCount.GetInt32());
        }

        if (then.TryGetProperty("hasMore", out var hasMore))
        {
            page.HasMore.ShouldBe(hasMore.GetBoolean());
        }

        if (then.TryGetProperty("nextCursor", out var nextCursor))
        {
            if (nextCursor.ValueKind == JsonValueKind.Null)
            {
                page.NextCursor.ShouldBeNull();
            }
            else
            {
                page.NextCursor.ShouldNotBeNullOrEmpty();
            }
        }

        if (then.TryGetProperty("totalCount", out var totalCount))
        {
            (await store.CountAsync(filter)).ShouldBe(totalCount.GetInt32(), "the records the filter matches");
        }
    }

    private static async Task ConcurrentAppendsAsync(AcceptanceStore store, int appends, int queries, JsonElement then)
    {
        using var noFilter = JsonDocument.Parse("{}");
        using var firstPage = JsonDocument.Parse("""{ "limit": 20 }""");
        using var record = JsonDocument.Parse("{}");

        var appending = Enumerable.Range(0, appends).Select(_ => Task.Run(() => store.AppendAsync(record.RootElement), CancellationToken));
        var querying = Enumerable.Range(0, queries).Select(_ => Task.Run(() => store.QueryAsync(firstPage.RootElement), CancellationToken));
        Task[] all = [.. appending, .. querying];
        await Task.WhenAll(all);

        // Every append got its own sequence number and linked to the one before: one chain, no fork, no gap.
        (await store.SequencesAsync()).ShouldBe([.. Enumerable.Range(1, appends).Select(sequence => (long)sequence)]);
        var status = Intact(await store.VerifyAsync());
        status.RecordCount.ShouldBe(appends);

        if (then.TryGetProperty("query", out var query))
        {
            (await store.CountAsync(noFilter.RootElement)).ShouldBe(query.GetProperty("totalCount").GetInt32());
        }

        if (then.TryGetProperty("error", out var error))
        {
            error.GetBoolean().ShouldBeFalse("the work completed without an error");
        }
    }
}
