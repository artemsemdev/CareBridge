using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BuildingBlocks.Api.SampleApi.Widgets;
using BuildingBlocks.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>Cursor pagination through a list endpoint: page walking, pageSize + 1 detection and cursor rejection.</summary>
public sealed class PaginationTests
{
    private const string Widgets = "/api/v1/widgets";

    [Fact]
    public async Task ListWidgets_WalksEveryPageInOrder()
    {
        await using var factory = new SampleApiFactory();
        Seed(factory, count: 30);
        using var client = factory.CreateClient();

        var pages = await WalkAsync(client, pageSize: 10);

        pages.Select(page => page.Items.Count).ShouldBe([10, 10, 10]);
        pages.Select(page => page.HasMore).ShouldBe([true, true, false]);
        pages[^1].NextCursor.ShouldBeNull();
        pages.SelectMany(page => page.Items).Select(widget => widget.Number).ShouldBe(Enumerable.Range(1, 30).Select(n => (long)n));
    }

    [Fact]
    public async Task ListWidgets_WithoutPageSize_UsesTheDefault()
    {
        await using var factory = new SampleApiFactory();
        Seed(factory, count: 30);
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<PagedResponse<WidgetResponse>>(Widgets, TestContext.Current.CancellationToken);

        page!.Items.Count.ShouldBe(25);
        page.HasMore.ShouldBeTrue();
        page.NextCursor.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task ListWidgets_WithHmacSigningKey_WalksEveryPage()
    {
        await using var factory = new SampleApiFactory { CursorSigningKey = NewSigningKey() };
        Seed(factory, count: 7);
        using var client = factory.CreateClient();

        var pages = await WalkAsync(client, pageSize: 3);

        pages.Select(page => page.Items.Count).ShouldBe([3, 3, 1]);
    }

    [Fact]
    public async Task ListWidgets_WithTamperedCursor_Returns400ValidationProblem()
    {
        await using var factory = new SampleApiFactory();
        Seed(factory, count: 5);
        using var client = factory.CreateClient();
        var cursor = (await FirstPageAsync(client, Widgets, pageSize: 2)).NextCursor!;

        var bytes = Base64Url.DecodeFromChars(cursor);
        bytes[bytes.Length / 2] ^= 0x01;
        using var response = await client.GetAsync(
            $"{Widgets}?cursor={Base64Url.EncodeToString(bytes)}&pageSize=2", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors["cursor"].ShouldBe(["The cursor is invalid."]);
    }

    [Fact]
    public async Task ListWidgets_WithGarbageCursor_Returns400ValidationProblem()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{Widgets}?cursor=not%20a%20cursor", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors.ShouldContainKey("cursor");
    }

    [Fact]
    public async Task ListArchivedWidgets_WithCursorFromAnotherListing_Returns400ValidationProblem()
    {
        await using var factory = new SampleApiFactory();
        Seed(factory, count: 5);
        using var client = factory.CreateClient();
        var cursor = (await FirstPageAsync(client, Widgets, pageSize: 2)).NextCursor!;

        using var response = await client.GetAsync(
            $"{Widgets}/archived?cursor={cursor}", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, $"{Widgets}/archived");
        problem.Errors.ShouldContainKey("cursor");
    }

    [Fact]
    public async Task ListWidgets_WithCursorSignedByAnotherKey_Returns400ValidationProblem()
    {
        await using var issuer = new SampleApiFactory { CursorSigningKey = NewSigningKey() };
        Seed(issuer, count: 5);
        using var issuerClient = issuer.CreateClient();
        var cursor = (await FirstPageAsync(issuerClient, Widgets, pageSize: 2)).NextCursor!;

        await using var other = new SampleApiFactory { CursorSigningKey = NewSigningKey() };
        using var otherClient = other.CreateClient();
        using var response = await otherClient.GetAsync($"{Widgets}?cursor={cursor}", TestContext.Current.CancellationToken);

        await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task ListWidgets_WithPageSizeOutOfRange_Returns400ValidationProblem(int pageSize)
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{Widgets}?pageSize={pageSize}", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors["pageSize"].ShouldBe(["The page size must be between 1 and 100."]);
    }

    private static void Seed(SampleApiFactory factory, int count)
    {
        var store = factory.Services.GetRequiredService<WidgetStore>();
        for (var i = 1; i <= count; i++)
        {
            store.Add($"Widget {i}", $"PG-{i}", quantity: i);
        }
    }

    private static async Task<List<PagedResponse<WidgetResponse>>> WalkAsync(HttpClient client, int pageSize)
    {
        var pages = new List<PagedResponse<WidgetResponse>>();
        string? cursor = null;
        do
        {
            var route = cursor is null ? $"{Widgets}?pageSize={pageSize}" : $"{Widgets}?pageSize={pageSize}&cursor={cursor}";
            var page = await client.GetFromJsonAsync<PagedResponse<WidgetResponse>>(route, TestContext.Current.CancellationToken);
            pages.Add(page!);
            cursor = page!.NextCursor;
        }
        while (cursor is not null && pages.Count < 100);

        return pages;
    }

    private static async Task<PagedResponse<WidgetResponse>> FirstPageAsync(HttpClient client, string route, int pageSize) =>
        (await client.GetFromJsonAsync<PagedResponse<WidgetResponse>>($"{route}?pageSize={pageSize}", TestContext.Current.CancellationToken))!;

    private static string NewSigningKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
