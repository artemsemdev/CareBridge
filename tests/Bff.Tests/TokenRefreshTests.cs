using System.Net;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace Bff.Tests;

/// <summary>A BFF whose fixture the refresh tests change (short-lived tokens, refused refreshes).</summary>
public sealed class RefreshBffHost : BffHost;

/// <summary>
/// The access token refresh (ADR-018 §1): the session's token is refreshed when it expires within the threshold (one
/// minute), and a refused refresh ends the session.
/// </summary>
public sealed class TokenRefreshTests(RefreshBffHost host) : IClassFixture<RefreshBffHost>, IDisposable
{
    [Fact]
    public async Task AnExpiringAccessToken_IsRefreshed_AndTheApiGetsATokenExchangedFromTheNewOne()
    {
        host.Provider.AccessTokenLifetime = TimeSpan.FromSeconds(30);
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        var refreshes = host.Provider.RefreshCount;
        var exchanges = host.Provider.Exchanges.Count;

        using var first = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");
        using var second = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        host.Provider.RefreshCount.ShouldBe(refreshes + 2, "a 30-second token is inside the one-minute threshold on every request");

        // A new session token means a new cache key, so each refreshed token is exchanged once.
        var subjectTokens = host.Provider.Exchanges.Skip(exchanges).Select(exchange => exchange.SubjectToken).ToList();
        subjectTokens.Count.ShouldBe(2);
        subjectTokens.Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task ARefusedRefresh_EndsTheSession()
    {
        host.Provider.AccessTokenLifetime = TimeSpan.FromSeconds(30);
        using var session = await host.Factory.SignInAsync(Personas.Omar);
        var sessions = await host.Factory.CountSessionsAsync();
        host.Provider.RefuseRefresh = true;

        using var response = await session.Browser.GetApiAsync(BffPaths.User);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await host.Factory.CountSessionsAsync()).ShouldBe(sessions - 1);
    }

    [Fact]
    public async Task ATokenOutsideTheThreshold_IsNotRefreshed()
    {
        host.Provider.AccessTokenLifetime = TimeSpan.FromMinutes(5);
        using var session = await host.Factory.SignInAsync(Personas.Ava);
        var refreshes = host.Provider.RefreshCount;

        using var response = await session.Browser.GetApiAsync(BffPaths.User);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        host.Provider.RefreshCount.ShouldBe(refreshes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        host.Provider.RefuseRefresh = false;
        host.Provider.AccessTokenLifetime = TimeSpan.FromMinutes(5);
    }
}
