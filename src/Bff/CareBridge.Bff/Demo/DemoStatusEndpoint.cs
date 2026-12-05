using CareBridge.Bff.Configuration;
using CareBridge.Bff.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Demo;

/// <summary>
/// <c>GET /bff/demo/status</c> (#99, for the demo banner of #100): whether the data is synthetic, the seed of the demo
/// dataset and when the synthetic data generator last reset the demo. Anonymous, so the banner shows before sign-in, and
/// safe to be: it holds no patient data and nothing about a user. Like every <c>/bff</c> request it needs
/// <c>X-CSRF: 1</c>. The answer is cached for <see cref="CacheDuration"/>, so an anonymous caller cannot make the BFF
/// query its database on every request.
/// </summary>
internal static class DemoStatusEndpoint
{
    /// <summary>How long one answer is reused.</summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);

    private const string CacheKey = "bff:demo-status";

    public static IEndpointRouteBuilder MapDemoStatus(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(BffPaths.DemoStatus, GetAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task<IResult> GetAsync(HttpContext httpContext, BffDbContext db, IOptions<BffOptions> options, IMemoryCache cache)
    {
        if (!cache.TryGetValue(CacheKey, out DemoStatusResponse? status) || status is null)
        {
            var latest = await db.DemoRuns.AsNoTracking()
                .OrderByDescending(run => run.CompletedAt)
                .Select(run => new { run.CompletedAt, run.Seed })
                .FirstOrDefaultAsync(httpContext.RequestAborted);
            status = latest is null
                ? new DemoStatusResponse(null, options.Value.Demo.Seed, Synthetic: true)
                : new DemoStatusResponse(latest.CompletedAt.ToUniversalTime(), latest.Seed, Synthetic: true);
            cache.Set(CacheKey, status, CacheDuration);
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(status);
    }
}

/// <summary>The body of <c>GET /bff/demo/status</c>.</summary>
/// <param name="LastResetAt">When the synthetic data generator last completed a run, in UTC; <see langword="null"/> before the first one.</param>
/// <param name="Seed">The seed of that run's dataset, or the configured demo seed (<c>Bff:Demo:Seed</c>) before the first one.</param>
/// <param name="Synthetic">Always <see langword="true"/>: CareBridge holds synthetic data only (ADR-010).</param>
public sealed record DemoStatusResponse(DateTimeOffset? LastResetAt, int Seed, bool Synthetic);
