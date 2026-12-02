using System.Net;
using System.Net.Http.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Bff.Tests;

/// <summary>A BFF with a rate limit of <see cref="PermitLimit"/> requests per user and minute.</summary>
public sealed class RateLimitedBffHost : BffHost
{
    /// <summary>The permits per window.</summary>
    public const int PermitLimit = 5;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["Bff:RateLimiting:PermitLimit"] = PermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Bff:RateLimiting:Window"] = "00:10:00",
    };
}

/// <summary>The per-user rate limit of <c>/api</c> and <c>/bff</c> (#49): a window per <c>sub</c>, else per IP address.</summary>
public sealed class RateLimitTests(RateLimitedBffHost host) : IClassFixture<RateLimitedBffHost>
{
    [Fact]
    public async Task EachUser_HasItsOwnWindow_AndTheExcessGets429ProblemDetails_WithRetryAfter()
    {
        // Each sign-in spends one anonymous permit of this client's IP address on GET /bff/login.
        using var cora = await host.Factory.SignInAsync(Personas.Cora);
        using var omar = await host.Factory.SignInAsync(Personas.Omar);

        for (var request = 0; request < RateLimitedBffHost.PermitLimit; request++)
        {
            using var allowed = await cora.Browser.GetApiAsync(BffPaths.User);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var limited = await cora.Browser.GetApiAsync(BffPaths.User);
        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await limited.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken)).ShouldNotBeNull().Status.ShouldBe(429);
        limited.Headers.RetryAfter.ShouldNotBeNull();

        using var proxied = await cora.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/items");
        proxied.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "the proxied API shares the user's window");

        using var otherUser = await omar.Browser.GetApiAsync(BffPaths.User);
        otherUser.StatusCode.ShouldBe(HttpStatusCode.OK, "another user has a window of its own");

        // Anonymous callers share their IP address's window: two permits went to the logins above.
        using var anonymous = host.Factory.CreateBrowser();
        var statuses = new List<HttpStatusCode>();
        for (var request = 0; request < RateLimitedBffHost.PermitLimit; request++)
        {
            using var response = await anonymous.GetApiAsync(BffPaths.User);
            statuses.Add(response.StatusCode);
        }

        statuses.ShouldContain(HttpStatusCode.Unauthorized);
        statuses[^1].ShouldBe(HttpStatusCode.TooManyRequests);

        // Navigations outside /api and /bff are not limited.
        using var health = await anonymous.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        health.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
