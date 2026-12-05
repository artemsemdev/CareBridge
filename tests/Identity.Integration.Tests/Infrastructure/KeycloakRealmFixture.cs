using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using CareBridge.BuildingBlocks.Testing.DistributedApplications;
using CareBridge.Hosting;

namespace Identity.Integration.Tests.Infrastructure;

/// <summary>
/// Starts Keycloak once for the tests in a class, wired exactly as the AppHost wires it: through
/// <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>, with the realm file from
/// <c>infra/keycloak</c> (copied next to the test assembly) and generated secret parameters. Nothing else starts.
/// </summary>
/// <remarks>
/// The type argument of <see cref="AspireAppFixture{TAppHost}"/> names no AppHost project: the builder is an empty
/// testing builder (<see cref="CreateBuilderAsync"/>) and the only resource is the one added in
/// <see cref="ConfigureBuilder"/>.
/// </remarks>
public sealed class KeycloakRealmFixture : AspireAppFixture<KeycloakRealmFixture>
{
    /// <summary>The BFF URL passed to the realm. Nothing listens there: the tests read the redirect, never follow it.</summary>
    public static readonly Uri BffUrl = new("https://localhost:7100");

    private CareBridgeIdentityResources? _identity;

    /// <summary>Gets the resources the helper returned.</summary>
    public CareBridgeIdentityResources Identity =>
        _identity ?? throw new InvalidOperationException("Keycloak has not been added yet.");

    /// <inheritdoc />
    protected override IEnumerable<string> ResourcesToWaitFor => [CareBridgeIdentityHostingExtensions.KeycloakResourceName];

    /// <inheritdoc />
    protected override bool UseArm64SqlSidecar => false;

    /// <summary>Creates a client that signs in through the realm as the BFF does.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The client. The caller disposes it.</returns>
    public async Task<OidcLoginClient> CreateLoginClientAsync(CancellationToken cancellationToken)
    {
        var authority = await Identity.Authority.GetValueAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The authority has no value.");
        var clientSecret = await Identity.BffClientSecret.Resource.GetValueAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The BFF client secret has no value.");

        return new OidcLoginClient(
            new Uri(authority),
            CareBridgeIdentityHostingExtensions.BffClientId,
            clientSecret,
            new Uri(BffUrl, "/signin-oidc"));
    }

    /// <summary>Gets the generated password of a persona.</summary>
    /// <param name="userName">The Keycloak user name, for example <c>dr.lee</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The password.</returns>
    public async Task<string> GetPasswordAsync(string userName, CancellationToken cancellationToken) =>
        await Identity.PersonaPasswords[userName].Resource.GetValueAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The password of '{userName}' has no value.");

    /// <summary>
    /// Asks the realm's token endpoint for a client credentials token as a machine client (#73), as the device simulator
    /// does, with its generated client secret unless <paramref name="clientSecret"/> is given.
    /// </summary>
    /// <param name="clientId">The machine client's ID, for example <c>carebridge-device-simulator</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <param name="clientSecret">Another secret to send, for the refusal tests.</param>
    /// <param name="scope">The scope to ask for, for example an audience's client scope (#99); none by default.</param>
    /// <returns>The token endpoint's response. The caller disposes it.</returns>
    public async Task<HttpResponseMessage> RequestClientCredentialsAsync(string clientId, CancellationToken cancellationToken, string? clientSecret = null, string? scope = null)
    {
        var authority = await Identity.Authority.GetValueAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The authority has no value.");
        clientSecret ??= await Identity.MachineClientSecrets[clientId].Resource.GetValueAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The client secret of '{clientId}' has no value.");

        using var http = new HttpClient();
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        };
        if (scope is not null)
        {
            fields["scope"] = scope;
        }

        using var form = new FormUrlEncodedContent(fields);
        return await http.PostAsync(new Uri($"{authority}/protocol/openid-connect/token"), form, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets a client credentials access token of a machine client (#73).</summary>
    /// <param name="clientId">The machine client's ID.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <param name="scope">The scope to ask for; none by default.</param>
    /// <returns>The access token.</returns>
    public async Task<string> GetClientCredentialsTokenAsync(string clientId, CancellationToken cancellationToken, string? scope = null)
    {
        using var response = await RequestClientCredentialsAsync(clientId, cancellationToken, scope: scope).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"The realm refused the client credentials of '{clientId}': {(int)response.StatusCode} {body}");
        }

        return System.Text.Json.JsonElement.Parse(body).GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("The token response has no access_token.");
    }

    /// <inheritdoc />
    protected override Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync(CancellationToken cancellationToken) =>
        Task.FromResult(DistributedApplicationTestingBuilder.Create());

    /// <inheritdoc />
    protected override void ConfigureBuilder(IDistributedApplicationTestingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _identity = builder.AddCareBridgeKeycloak(
            Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"),
            BffUrl);
    }
}
