using System.Net;
using CareBridge.DeviceSimulator.Identity;
using DeviceSimulator.Tests.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DeviceSimulator.Tests.Identity;

/// <summary>
/// The simulator's client credentials identity: one discovery, a cached token refreshed a minute before it expires, a
/// fresh token after a <c>401</c>, and settings checked at start-up.
/// </summary>
public sealed class ClientCredentialsTests
{
    private const string ClientId = "carebridge-device-simulator";

    // A made-up value for a fake provider; never a real secret.
    private const string ClientSecret = "unit-test-placeholder";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetToken_PostsTheClientCredentialsToTheDiscoveredTokenEndpoint()
    {
        var issued = 0;
        var provider = new FakeIdentityProvider(ClientId, ClientSecret, () => $"token-{++issued}");
        using var tokens = TokenClient(provider, new FakeTimeProvider());

        (await tokens.GetTokenAsync(CancellationToken)).ShouldBe("token-1");

        provider.DiscoveryRequests.ShouldBe(1);
        provider.TokenRequests.ShouldBe(1);
        var form = provider.Handler.Requests.Single(request => request.Request.Method == HttpMethod.Post).Body.ShouldNotBeNull();
        form.ShouldContain("grant_type=client_credentials");
        form.ShouldContain($"client_id={ClientId}");
        form.ShouldNotContain("scope=", Case.Sensitive, "no scope unless one is configured");
    }

    [Fact]
    public async Task GetToken_CachesTheTokenUntilAMinuteBeforeItExpires()
    {
        var issued = 0;
        var provider = new FakeIdentityProvider(ClientId, ClientSecret, () => $"token-{++issued}", expiresIn: 300);
        var time = new FakeTimeProvider();
        using var tokens = TokenClient(provider, time);

        (await tokens.GetTokenAsync(CancellationToken)).ShouldBe("token-1");
        time.Advance(TimeSpan.FromMinutes(3.9));
        (await tokens.GetTokenAsync(CancellationToken)).ShouldBe("token-1");
        time.Advance(TimeSpan.FromMinutes(0.2));
        (await tokens.GetTokenAsync(CancellationToken)).ShouldBe("token-2");

        provider.DiscoveryRequests.ShouldBe(1, "the token endpoint is discovered once");
        provider.TokenRequests.ShouldBe(2);
    }

    [Fact]
    public async Task GetToken_InParallel_AsksForOneToken()
    {
        var issued = 0;
        var provider = new FakeIdentityProvider(ClientId, ClientSecret, () => $"token-{Interlocked.Increment(ref issued)}");
        using var tokens = TokenClient(provider, new FakeTimeProvider());

        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => tokens.GetTokenAsync(CancellationToken)));

        all.ShouldAllBe(token => token == "token-1");
        provider.TokenRequests.ShouldBe(1);
    }

    [Fact]
    public async Task GetToken_WrongSecret_ThrowsWithTheOAuthErrorButNotTheSecret()
    {
        var provider = new FakeIdentityProvider(ClientId, "another-placeholder", () => "token");
        using var tokens = TokenClient(provider, new FakeTimeProvider());

        var exception = await Should.ThrowAsync<HttpRequestException>(() => tokens.GetTokenAsync(CancellationToken));

        exception.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        exception.Message.ShouldContain("unauthorized_client");
        exception.Message.ShouldNotContain(ClientSecret);
    }

    [Fact]
    public async Task Handler_SendsTheBearerTokenAndGetsANewOneAfterA401()
    {
        var issued = 0;
        var provider = new FakeIdentityProvider(ClientId, ClientSecret, () => $"token-{++issued}");
        using var tokens = TokenClient(provider, new FakeTimeProvider());
        var api = new StubHandler(request => new HttpResponseMessage(
            request.Headers.Authorization?.Parameter == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
        using var handler = new ClientCredentialsHandler(tokens) { InnerHandler = api };
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://monitoring.test") };

        using (var refused = await client.GetAsync(new Uri("/first", UriKind.Relative), CancellationToken))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var accepted = await client.GetAsync(new Uri("/second", UriKind.Relative), CancellationToken);

        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Select(request => (request.Request.Headers.Authorization?.Scheme, request.Request.Headers.Authorization?.Parameter))
            .ShouldBe([("Bearer", "token-1"), ("Bearer", "token-2")]);
    }

    [Theory]
    [InlineData(null, ClientId, ClientSecret, false, "Authority")]
    [InlineData("not a url", ClientId, ClientSecret, false, "Authority")]
    [InlineData("ftp://identity.test", ClientId, ClientSecret, false, "Authority")]
    [InlineData("http://identity.test", ClientId, ClientSecret, false, "HTTPS")]
    [InlineData("https://identity.test", null, ClientSecret, false, "ClientId")]
    [InlineData("https://identity.test", ClientId, " ", false, "ClientSecret")]
    public void Validator_RefusesUnusableSettings(string? authority, string? clientId, string? clientSecret, bool development, string expected)
    {
        var validator = new ClientCredentialsOptionsValidator(new TestEnvironment(development));

        var result = validator.Validate(null, new ClientCredentialsOptions { Authority = authority, ClientId = clientId, ClientSecret = clientSecret });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain(expected);
    }

    [Theory]
    [InlineData("https://identity.test/realms/carebridge", false, false)]
    [InlineData("http://localhost:8080/realms/carebridge", true, false)]
    [InlineData("http://keycloak:8080/realms/carebridge", false, true)]
    public void Validator_AcceptsHttpsAndLocalHttp(string authority, bool development, bool allowHttpMetadata)
    {
        var validator = new ClientCredentialsOptionsValidator(new TestEnvironment(development));

        var result = validator.Validate(null, new ClientCredentialsOptions
        {
            Authority = authority,
            ClientId = ClientId,
            ClientSecret = ClientSecret,
            AllowHttpMetadata = allowHttpMetadata,
        });

        result.Succeeded.ShouldBeTrue(result.FailureMessage);
    }

    private static ClientCredentialsTokenClient TokenClient(FakeIdentityProvider provider, TimeProvider time) =>
        new(
            new StubHttpClientFactory(provider.Handler),
            Options.Create(new ClientCredentialsOptions
            {
                Authority = FakeIdentityProvider.Authority,
                ClientId = ClientId,
                ClientSecret = ClientSecret,
                AllowHttpMetadata = true,
            }),
            time);

    private sealed class TestEnvironment(bool development) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = development ? Environments.Development : Environments.Production;

        public string ApplicationName { get; set; } = "CareBridge.DeviceSimulator";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
