using System.Net;
using Azure.Core;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.Configuration;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bff.Tests;

/// <summary>The BFF configured for Microsoft Entra External ID, as the AppHost publishes it (#60).</summary>
public sealed class EntraBffHost : BffHost
{
    /// <summary>The tenant ID in the scope template; any GUID, nothing is looked up.</summary>
    public const string TenantId = "4f2c1b9e-0d6a-4c1e-9a3b-2e7d5f8c6a10";

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["Bff:IdentityProvider"] = nameof(BffIdentityProvider.EntraExternalId),
        ["Bff:ApiScopeTemplate"] = $"api://{TenantId}/{BffOptions.AudiencePlaceholder}/access_as_user",
    };
}

/// <summary>
/// The Entra External ID path (#60, docs/architecture/identity.md). Entra has no token exchange (RFC 8693): the BFF signs
/// in with <c>offline_access</c> and redeems the session's refresh token for each API's delegated scope,
/// <c>api://{tenant ID}/{audience}/access_as_user</c>, one token per audience as with Keycloak. The fake provider plays
/// Entra's part; no Microsoft service is called.
/// </summary>
public sealed class EntraExternalIdTests(EntraBffHost host) : IClassFixture<EntraBffHost>
{
    [Fact]
    public async Task SignIn_AsksForARefreshToken()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        host.Provider.AuthorizationScopes.Last().Split(' ').ShouldBe(["openid", "profile", "offline_access"], ignoreOrder: true);
    }

    [Fact]
    public async Task EachContext_GetsATokenForItsApiScope_FromTheRefreshToken_AndNeverATokenExchange()
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        var exchanges = host.Provider.Exchanges.Count;
        var before = host.Provider.ScopedRefreshes.Count;

        using var first = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");
        using var second = await session.Browser.GetApiAsync($"/api/{BffFactory.SecondContextName}/x");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var firstEcho = await first.ReadEchoAsync();
        firstEcho.Audience.ShouldBe(BffFactory.ContextAudience);
        firstEcho.Subject.ShouldBe(Personas.DrLee.Subject);
        (await second.ReadEchoAsync()).Audience.ShouldBe(BffFactory.SecondContextAudience);

        host.Provider.ScopedRefreshes.Skip(before).ShouldBe(
        [
            $"api://{EntraBffHost.TenantId}/{BffFactory.ContextAudience}/access_as_user",
            $"api://{EntraBffHost.TenantId}/{BffFactory.SecondContextAudience}/access_as_user",
        ]);
        host.Provider.Exchanges.Count.ShouldBe(exchanges);
    }

    [Fact]
    public async Task TheTokenForAScope_IsCached_AndTheSessionKeepsItsRefreshToken()
    {
        using var session = await host.Factory.SignInAsync(Personas.Ava);
        var before = host.Provider.ScopedRefreshes.Count;

        for (var call = 0; call < 3; call++)
        {
            using var response = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        host.Provider.ScopedRefreshes.Skip(before).ShouldHaveSingleItem("one redemption, then the cached token until shortly before expiry");
        // The session itself is untouched: no session refresh was needed to get the API token.
        using var me = await session.Browser.GetApiAsync("/bff/user");
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}

/// <summary>The configuration rules of the Entra External ID mode and of the Key Vault key ring protection (#60).</summary>
public sealed class EntraConfigurationTests
{
    [Fact]
    public void ScopeFor_DefaultsToTheAudience_AndFollowsTheTemplate()
    {
        var options = new BffOptions();
        options.ScopeFor("carebridge-care-management").ShouldBe("carebridge-care-management");

        options.ApiScopeTemplate = "api://tenant/{audience}/access_as_user";
        options.ScopeFor("carebridge-care-management").ShouldBe("api://tenant/carebridge-care-management/access_as_user");
    }

    [Fact]
    public void EntraExternalId_NeedsAnApiScopeTemplate_WithTheAudiencePlaceholder()
    {
        var options = ValidOptions();
        options.IdentityProvider = BffIdentityProvider.EntraExternalId;

        Validate(options).FailureMessage.ShouldNotBeNull().ShouldContain("Bff:ApiScopeTemplate");

        options.ApiScopeTemplate = "api://tenant/carebridge/access_as_user";
        Validate(options).FailureMessage.ShouldNotBeNull().ShouldContain("{audience}");

        options.ApiScopeTemplate = "api://tenant/{audience}/access_as_user";
        Validate(options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://cb-dev-kv.vault.azure.net/keys/bff-dataprotection")]
    [InlineData("/keys/bff-dataprotection")]
    public void AKeyVaultKeyUri_MustBeAbsoluteHttps(string uri)
    {
        var options = ValidOptions();
        options.DataProtection.KeyVaultKeyUri = new Uri(uri, UriKind.RelativeOrAbsolute);

        Validate(options).Failed.ShouldBeTrue();

        options.DataProtection.KeyVaultKeyUri = new Uri("https://cb-dev-kv.vault.azure.net/keys/bff-dataprotection");
        Validate(options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task WithAKeyVaultKey_TheKeyRingIsEncryptedWithIt_UsingTheHostsCredential()
    {
        await using var provider = await FakeOidcProvider.StartAsync();
        await using var echo = await EchoApi.StartAsync();
        var credential = new UnusedCredential();
        await using var factory = new BffFactory(
            provider,
            echo,
            new Dictionary<string, string?> { ["Bff:DataProtection:KeyVaultKeyUri"] = "https://cb-dev-kv.vault.azure.net/keys/bff-dataprotection" },
            services => services.AddSingleton<TokenCredential>(credential));

        var keyManagement = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        keyManagement.XmlEncryptor.ShouldNotBeNull().GetType().Name.ShouldBe("AzureKeyVaultXmlEncryptor");

        // A new key is wrapped before it is stored, with a token for Key Vault from the host's credential (the managed
        // identity in Azure). The fake refuses, so no key is ever written unwrapped.
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");
        Should.Throw<Exception>(() => protector.Protect("session"));
        credential.Scopes.ShouldContain("https://vault.azure.net/.default");
    }

    [Fact]
    public async Task WithoutAKeyVaultKey_TheKeyRingIsNotEncryptedByKeyVault()
    {
        await using var provider = await FakeOidcProvider.StartAsync();
        await using var echo = await EchoApi.StartAsync();
        await using var factory = new BffFactory(provider, echo);

        var keyManagement = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;

        (keyManagement.XmlEncryptor?.GetType().Name).ShouldNotBe("AzureKeyVaultXmlEncryptor");
    }

    private static BffOptions ValidOptions() => new()
    {
        Authority = "https://login.example.test/tenant/v2.0",
        ClientId = "11111111-2222-3333-4444-555555555555",
        ClientSecret = "test-only",
    };

    private static ValidateOptionsResult Validate(BffOptions options) => new BffOptionsValidator().Validate(null, options);

    /// <summary>A credential that records the requested scopes and refuses every request; the tests never reach Azure.</summary>
    private sealed class UnusedCredential : TokenCredential
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _scopes = new();

        public IReadOnlyCollection<string> Scopes => _scopes;

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            foreach (var scope in requestContext.Scopes)
            {
                _scopes.Enqueue(scope);
            }

            throw new InvalidOperationException("No Azure in tests.");
        }

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
