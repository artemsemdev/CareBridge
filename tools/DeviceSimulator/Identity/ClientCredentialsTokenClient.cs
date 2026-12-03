using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace CareBridge.DeviceSimulator.Identity;

/// <summary>
/// Gets and caches the simulator's access token with the client credentials grant (RFC 6749 §4.4): the token endpoint
/// from the authority's discovery document, the client ID and secret in the form body. A token is reused until a minute
/// before it expires; <see cref="Invalidate"/> drops it after the API refused it. A singleton, so the cache is shared; its
/// requests go through the named client <see cref="HttpClientName"/>, which has the standard resilience handler of
/// ServiceDefaults, so a transient failure of the identity provider is retried.
/// </summary>
/// <param name="httpClientFactory">Creates the client for the identity provider.</param>
/// <param name="options">The client credentials.</param>
/// <param name="timeProvider">The clock of the token's expiry.</param>
internal sealed class ClientCredentialsTokenClient(IHttpClientFactory httpClientFactory, IOptions<ClientCredentialsOptions> options, TimeProvider timeProvider) : IDisposable
{
    /// <summary>The name of the <see cref="HttpClient"/> for the identity provider.</summary>
    public const string HttpClientName = "carebridge-identity";

    /// <summary>How long before its expiry a cached token is replaced.</summary>
    internal static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Uri? _tokenEndpoint;
    private (string Token, DateTimeOffset RefreshAt)? _cached;

    /// <summary>Gets a valid access token, from the cache or from the token endpoint.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The access token.</returns>
    /// <exception cref="HttpRequestException">The identity provider refused the request or could not be reached.</exception>
    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_cached is { } fresh && timeProvider.GetUtcNow() < fresh.RefreshAt)
        {
            return fresh.Token;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is { } cached && timeProvider.GetUtcNow() < cached.RefreshAt)
            {
                return cached.Token;
            }

            var settings = options.Value;
            using var httpClient = httpClientFactory.CreateClient(HttpClientName);
            _tokenEndpoint ??= await DiscoverTokenEndpointAsync(httpClient, settings, cancellationToken);

            var form = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId!,
                ["client_secret"] = settings.ClientSecret!,
            };
            if (!string.IsNullOrWhiteSpace(settings.Scope))
            {
                form["scope"] = settings.Scope;
            }

            using var content = new FormUrlEncodedContent(form);
            using var response = await httpClient.PostAsync(_tokenEndpoint, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // The body of an error response names the OAuth error (invalid_client, unauthorized_client), never a secret.
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException(
                    $"The token endpoint refused the client credentials of '{settings.ClientId}': {(int)response.StatusCode} {error}",
                    inner: null,
                    response.StatusCode);
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new HttpRequestException("The token endpoint returned no token.");
            if (string.IsNullOrEmpty(token.AccessToken))
            {
                throw new HttpRequestException("The token endpoint returned no access_token.");
            }

            var lifetime = TimeSpan.FromSeconds(Math.Max(token.ExpiresIn, 0));
            var margin = lifetime > RefreshMargin * 2 ? RefreshMargin : lifetime / 2;
            _cached = (token.AccessToken, timeProvider.GetUtcNow() + lifetime - margin);
            return token.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Drops the cached token, so the next request gets a new one (after a <c>401</c>).</summary>
    public void Invalidate() => _cached = null;

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private static async Task<Uri> DiscoverTokenEndpointAsync(HttpClient httpClient, ClientCredentialsOptions settings, CancellationToken cancellationToken)
    {
        var discovery = new Uri($"{settings.Authority!.TrimEnd('/')}/.well-known/openid-configuration");
        var document = await httpClient.GetFromJsonAsync<DiscoveryDocument>(discovery, cancellationToken)
            ?? throw new HttpRequestException($"The discovery document at {discovery} is empty.");

        return Uri.TryCreate(document.TokenEndpoint, UriKind.Absolute, out var endpoint)
            ? endpoint
            : throw new HttpRequestException($"The discovery document at {discovery} has no token_endpoint.");
    }

    private sealed record DiscoveryDocument([property: JsonPropertyName("token_endpoint")] string? TokenEndpoint);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
