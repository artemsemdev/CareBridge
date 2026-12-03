using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// <c>GET /api/v1/cases</c>: cursor pagination in the documented order and every filter. The database is shared with the
/// other tests (and holds the demo caseload), so every test opens cases under its own patient reference prefix and
/// filters on it.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class ListCasesTests(CareManagementApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ListCases_InPages_ReturnsEveryCaseOnceNewestDischargeFirst()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();

        // Two cases share a discharge date, so the id decides their order.
        int[] daysAgo = [3, 1, 7, 1, 5];
        for (var i = 0; i < daysAgo.Length; i++)
        {
            await CaseApi.OpenAsync(client, $"{prefix}{i}", CaseApi.Today.AddDays(-daysAgo[i]));
        }

        var pages = new List<PagedResponse<CaseListItem>>();
        string? cursor = null;
        do
        {
            var page = await ListAsync(client, $"patientRef={prefix}&pageSize=2" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));
            pages.Add(page);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        pages.Select(page => page.Items.Count).ShouldBe([2, 2, 1]);
        pages.Select(page => page.HasMore).ShouldBe([true, true, false]);
        var items = pages.SelectMany(page => page.Items).ToList();
        items.Select(item => item.Id).ShouldBeUnique();
        items.Select(item => item.Id).ShouldBe(
            items.OrderByDescending(item => item.DischargeDate).ThenByDescending(item => item.Id.ToString(), StringComparer.Ordinal).Select(item => item.Id),
            "discharge date descending, then id descending (PostgreSQL's uuid order, which is the order of the text form)");
        items.Select(item => item.DischargeDate).ShouldBe([.. daysAgo.Order().Select(days => CaseApi.Today.AddDays(-days))]);
    }

    [IntegrationFact]
    public async Task ListCases_ByStatus_ReturnsOnlyThoseStatuses()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();
        var (active, _) = await CaseApi.OpenAsync(client, $"{prefix}1");
        var (onHold, onHoldTag) = await CaseApi.OpenAsync(client, $"{prefix}2");
        var (closed, closedTag) = await CaseApi.OpenAsync(client, $"{prefix}3");
        (await CaseApi.TransitionAsync(client, onHold.Id, new { action = "putOnHold", reason = "Travelling." }, onHoldTag)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await CaseApi.TransitionAsync(client, closed.Id, new { action = "close", outcome = "goalsMet" }, closedTag)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var both = await ListAsync(client, $"patientRef={prefix}&status=onHold&status=closed");
        var activeOnly = await ListAsync(client, $"patientRef={prefix}&status=active");

        both.Items.Select(item => item.Id).ShouldBe([onHold.Id, closed.Id], ignoreOrder: true);
        both.Items.Single(item => item.Id == closed.Id).Status.ShouldBe(CaseStatus.Closed);
        activeOnly.Items.Select(item => item.Id).ShouldBe([active.Id]);
    }

    [IntegrationFact]
    public async Task ListCases_ByDischargeRange_IncludesBothEnds()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();
        var (old, _) = await CaseApi.OpenAsync(client, $"{prefix}1", CaseApi.Today.AddDays(-20));
        var (from, _) = await CaseApi.OpenAsync(client, $"{prefix}2", CaseApi.Today.AddDays(-10));
        var (to, _) = await CaseApi.OpenAsync(client, $"{prefix}3", CaseApi.Today.AddDays(-5));
        var (recent, _) = await CaseApi.OpenAsync(client, $"{prefix}4", CaseApi.Today.AddDays(-1));

        var range = await ListAsync(client, $"patientRef={prefix}&dischargedFrom={Date(-10)}&dischargedTo={Date(-5)}");
        var fromOnly = await ListAsync(client, $"patientRef={prefix}&dischargedFrom={Date(-5)}");
        var toOnly = await ListAsync(client, $"patientRef={prefix}&dischargedTo={Date(-10)}");

        range.Items.Select(item => item.Id).ShouldBe([to.Id, from.Id]);
        fromOnly.Items.Select(item => item.Id).ShouldBe([recent.Id, to.Id]);
        toOnly.Items.Select(item => item.Id).ShouldBe([from.Id, old.Id]);
    }

    [IntegrationFact]
    public async Task ListCases_ByPatientRefPrefix_MatchesTheStartOfTheReferenceIgnoringCase()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();
        var (first, _) = await CaseApi.OpenAsync(client, $"{prefix}10");
        var (second, _) = await CaseApi.OpenAsync(client, $"{prefix}11");
        var (other, _) = await CaseApi.OpenAsync(client, $"{prefix}20");

        var narrowed = await ListAsync(client, $"patientRef={prefix.ToLowerInvariant()}1");
        var exact = await ListAsync(client, $"patientRef=%20{prefix}20%20");

        narrowed.Items.Select(item => item.Id).ShouldBe([first.Id, second.Id], ignoreOrder: true);
        exact.Items.Select(item => item.Id).ShouldBe([other.Id]);
        exact.Items[0].PatientRef.ShouldBe($"{prefix}20");
    }

    public static TheoryData<string> Sorts => [.. CaseListSort.All.Select(sort => sort.Value)];

    [IntegrationTheory]
    [MemberData(nameof(Sorts))]
    public async Task ListCases_EverySort_PagesThroughEveryCaseOnceInItsOrder(string sort)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();

        // Eleven cases with ties on every sort column, so the id has to break them across page boundaries: discharge
        // dates repeat, statuses repeat (set directly, the API cannot reopen a case) and so do opening times.
        int[] daysAgo = [3, 1, 3, 5, 1, 3, 2, 5, 1, 4, 3];
        string[] statuses = ["Open", "Active", "OnHold", "Readmitted", "Closed"];
        var openedAt = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < daysAgo.Length; i++)
        {
            var (opened, _) = await CaseApi.OpenAsync(client, $"{prefix}{i:D2}", CaseApi.Today.AddDays(-daysAgo[i]));
            var at = openedAt.AddMinutes(i % 4).ToString("yyyy-MM-dd HH:mm:sszzz", CultureInfo.InvariantCulture);
            await CaseApi.ScalarAsync(
                factory.Database,
                $"UPDATE cases SET status = '{statuses[(i * 3) % statuses.Length]}', opened_at = '{at}' WHERE id = @id",
                opened.Id);
        }

        var items = new List<CaseListItem>();
        var pageCount = 0;
        string? cursor = null;
        do
        {
            var page = await ListAsync(client, $"patientRef={prefix}&sort={Uri.EscapeDataString(sort)}&pageSize=3" + CursorParam(cursor));
            items.AddRange(page.Items);
            pageCount++;
            cursor = page.NextCursor;
            page.HasMore.ShouldBe(cursor is not null);
        }
        while (cursor is not null);

        pageCount.ShouldBe(4);
        items.Count.ShouldBe(daysAgo.Length);
        items.Select(item => item.Id).ShouldBeUnique();
        items.Select(item => item.Id).ShouldBe(Expected(items, CaseListSort.All.Single(value => value.Value == sort)));
        items.Select(item => item.Status).Distinct().Count().ShouldBe(statuses.Length);
    }

    [IntegrationFact]
    public async Task ListCases_StatusSort_FollowsTheLifecycleNotTheAlphabet()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();
        string[] statuses = ["Closed", "Readmitted", "OnHold", "Active", "Open"];
        for (var i = 0; i < statuses.Length; i++)
        {
            var (opened, _) = await CaseApi.OpenAsync(client, $"{prefix}{i}");
            await CaseApi.ScalarAsync(factory.Database, $"UPDATE cases SET status = '{statuses[i]}' WHERE id = @id", opened.Id);
        }

        var ascending = await ListAsync(client, $"patientRef={prefix}&sort=status");
        var descending = await ListAsync(client, $"patientRef={prefix}&sort=-status");

        CaseStatus[] lifecycle = [CaseStatus.Open, CaseStatus.Active, CaseStatus.OnHold, CaseStatus.Readmitted, CaseStatus.Closed];
        ascending.Items.Select(item => item.Status).ShouldBe(lifecycle);
        descending.Items.Select(item => item.Status).ShouldBe(Enumerable.Reverse(lifecycle));
    }

    [IntegrationTheory]
    [InlineData("status", "-openedAt")]
    [InlineData("-dischargeDate", "dischargeDate")]
    [InlineData("openedAt", null)]
    public async Task ListCases_CursorOfAnotherSort_Returns400OnCursor(string issuedFor, string? usedWith)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var prefix = CaseApi.NewPatientPrefix();
        await CaseApi.OpenAsync(client, $"{prefix}1");
        await CaseApi.OpenAsync(client, $"{prefix}2");
        var first = await ListAsync(client, $"patientRef={prefix}&sort={Uri.EscapeDataString(issuedFor)}&pageSize=1");
        var cursor = first.NextCursor.ShouldNotBeNull();

        var sortParam = usedWith is null ? string.Empty : $"&sort={Uri.EscapeDataString(usedWith)}";
        using var mismatched = await client.GetAsync($"/api/v1/cases?patientRef={prefix}&pageSize=1{sortParam}{CursorParam(cursor)}", CancellationToken);
        using var matching = await client.GetAsync($"/api/v1/cases?patientRef={prefix}&pageSize=1&sort={Uri.EscapeDataString(issuedFor)}{CursorParam(cursor)}", CancellationToken);

        (await CaseApi.ShouldBeValidationProblemAsync(mismatched)).ShouldBe(["cursor"]);
        matching.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [IntegrationTheory]
    [InlineData("status=pending", "status")]
    [InlineData("sort=name", "sort")]
    [InlineData("sort=DischargeDate", "sort")]
    [InlineData("sort=%2BdischargeDate", "sort")]
    [InlineData("sort=-", "sort")]
    [InlineData("sort=status&sort=-status", "sort")]
    [InlineData("status=active&status=Active", "status")]
    [InlineData("dischargedFrom=2026-03-02&dischargedTo=2026-03-01", "dischargedTo")]
    [InlineData("patientRef=Smith", "patientRef")]
    [InlineData("patientRef=PT-12345678901", "patientRef")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    public async Task ListCases_InvalidParameter_Returns400NamingIt(string query, string parameter)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/cases?{query}", CancellationToken);

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe([parameter]);
    }

    /// <summary>
    /// The order a sort promises, computed here: the sort column, then the id (PostgreSQL's uuid order, which is the
    /// order of the text form), both in the sort's direction.
    /// </summary>
    private static IEnumerable<Guid> Expected(IEnumerable<CaseListItem> items, CaseListSort sort)
    {
        Func<CaseListItem, IComparable> key = sort.Key switch
        {
            CaseSortKey.DischargeDate => item => item.DischargeDate,
            CaseSortKey.OpenedAt => item => item.OpenedAt,
            _ => item => CaseListSort.StatusRank(item.Status),
        };
        var ordered = sort.Descending
            ? items.OrderByDescending(key).ThenByDescending(item => item.Id.ToString(), StringComparer.Ordinal)
            : items.OrderBy(key).ThenBy(item => item.Id.ToString(), StringComparer.Ordinal);
        return ordered.Select(item => item.Id);
    }

    private static string CursorParam(string? cursor) => cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}";

    private static string Date(int days) => CaseApi.Today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<PagedResponse<CaseListItem>> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"/api/v1/cases?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<PagedResponse<CaseListItem>>(CaseApi.Json, CancellationToken)).ShouldNotBeNull();
    }
}
