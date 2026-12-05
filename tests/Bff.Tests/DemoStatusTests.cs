using System.Net;
using System.Text.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Demo;
using CareBridge.Bff.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Tests;

/// <summary>
/// <c>GET /bff/demo/status</c> (#99, the contract of the demo banner, #100): anonymous, synthetic flag, seed and the time
/// of the last demo reset, which the synthetic data generator records in <c>demo_runs</c>. Nothing else.
/// </summary>
public sealed class DemoStatusTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeforeAnyRun_AnAnonymousCaller_GetsTheConfiguredSeedAndNoResetTime()
    {
        await using var host = await DemoHost.StartAsync(seed: "7");
        using var browser = host.Factory.CreateBrowser();

        using var response = await GetStatusAsync(browser);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        body.ShouldSatisfyAllConditions(
            () => body.GetProperty("lastResetAt").ValueKind.ShouldBe(JsonValueKind.Null),
            () => body.GetProperty("seed").GetInt32().ShouldBe(7),
            () => body.GetProperty("synthetic").GetBoolean().ShouldBeTrue());
    }

    [Fact]
    public async Task AfterRuns_TheLatestRunsTimeAndSeed_AreReported_AndNothingElse()
    {
        await using var host = await DemoHost.StartAsync();
        var latest = new DateTimeOffset(2026, 12, 4, 9, 30, 15, TimeSpan.Zero);
        await host.AddRunsAsync(
            new DemoRun { Id = Guid.CreateVersion7(), Seed = 42, CompletedAt = latest.AddDays(-1) },
            new DemoRun { Id = Guid.CreateVersion7(), Seed = 99, CompletedAt = latest });
        using var browser = host.Factory.CreateBrowser();

        using var response = await GetStatusAsync(browser);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        body.EnumerateObject().Select(property => property.Name).ShouldBe(["lastResetAt", "seed", "synthetic"], "no patient or user data");
        body.GetProperty("lastResetAt").GetDateTimeOffset().ShouldBe(latest);
        body.GetProperty("lastResetAt").GetString().ShouldEndWith("+00:00");
        body.GetProperty("seed").GetInt32().ShouldBe(99);
        body.GetProperty("synthetic").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task WithoutTheAntiForgeryHeader_Gets401LikeEveryBffRequest()
    {
        await using var host = await DemoHost.StartAsync();
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri(BffPaths.DemoStatus, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<HttpResponseMessage> GetStatusAsync(HttpClient browser)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BffPaths.DemoStatus, UriKind.Relative));
        request.Headers.Add(BffPaths.CsrfHeader, BffPaths.CsrfHeaderValue);
        return await browser.SendAsync(request, CancellationToken);
    }

    /// <summary>A BFF of its own per test: the status is cached, so the tests must not share one.</summary>
    private sealed class DemoHost(IReadOnlyDictionary<string, string?> settings) : BffHost
    {
        protected override IReadOnlyDictionary<string, string?> Settings { get; } = settings;

        public static async Task<DemoHost> StartAsync(string? seed = null)
        {
            var host = new DemoHost(seed is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["Bff:Demo:Seed"] = seed });
            await host.InitializeAsync();
            return host;
        }

        public async Task AddRunsAsync(params DemoRun[] runs)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
            db.DemoRuns.AddRange(runs);
            await db.SaveChangesAsync(CancellationToken);
        }
    }
}
