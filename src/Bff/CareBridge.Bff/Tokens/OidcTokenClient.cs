using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CareBridge.Bff.Tokens;

/// <summary>
/// The BFF's calls to the identity provider's token and revocation endpoints, as the confidential client: refresh
/// (RFC 6749 §6), token exchange to a context audience (RFC 8693) and revocation (RFC 7009). It uses the endpoints of
/// the OIDC handler's discovery document and the handler's back-channel <see cref="HttpClient"/>.
/// </summary>
internal sealed partial class OidcTokenClient(
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    TimeProvider timeProvider,
    ILogger<OidcTokenClient> logger)
{
    /// <summary>The RFC 8693 grant type.</summary>
    public const string TokenExchangeGrantType = "urn:ietf:params:oauth:grant-type:token-exchange";

    /// <summary>The RFC 8693 token type of an access token.</summary>
    public const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    private OpenIdConnectOptions Options => oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);

    /// <summary>Redeems a refresh token for new tokens.</summary>
    /// <param name="refreshToken">The session's refresh token.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The new tokens, or <see langword="null"/> if the identity provider refused (the session is over).</returns>
    public async Task<TokenResult?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);

        return await RequestTokenAsync(
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
            },
            "refresh",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Exchanges the session's access token for one that is valid only for <paramref name="audience"/>. Keycloak needs
    /// the audience both as the optional client scope that maps it (<c>scope</c>) and as the <c>audience</c>
    /// parameter: with only one of them it returns the wrong audience or an error (verified in #48).
    /// </summary>
    /// <param name="subjectToken">The session's access token.</param>
    /// <param name="audience">The context audience, for example <c>carebridge-care-management</c>.</param>
    /// <param name="scope">The client scope that maps the audience; with Keycloak the audience itself.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The exchanged token, or <see langword="null"/> if the identity provider refused.</returns>
    public async Task<TokenResult?> ExchangeAsync(string subjectToken, string audience, string scope, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectToken);
        ArgumentException.ThrowIfNullOrEmpty(audience);
        ArgumentException.ThrowIfNullOrEmpty(scope);

        return await RequestTokenAsync(
            new Dictionary<string, string>
            {
                ["grant_type"] = TokenExchangeGrantType,
                ["subject_token"] = subjectToken,
                ["subject_token_type"] = AccessTokenType,
                ["requested_token_type"] = AccessTokenType,
                ["audience"] = audience,
                ["scope"] = scope,
            },
            "token exchange",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Redeems the session's refresh token for an access token for one API scope (RFC 6749 §6 with <c>scope</c>): how
    /// Microsoft Entra ID issues tokens for more than one resource from one sign-in, since it has no RFC 8693 token
    /// exchange for this case. The session's own tokens are not replaced; a rotated refresh token in the response is
    /// dropped, because Entra keeps the session's refresh token valid.
    /// </summary>
    /// <param name="refreshToken">The session's refresh token.</param>
    /// <param name="scope">The API scope, for example <c>api://{tenant ID}/carebridge-care-management/access_as_user</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The token for the scope, or <see langword="null"/> if the identity provider refused.</returns>
    public async Task<TokenResult?> RedeemRefreshTokenForScopeAsync(string refreshToken, string scope, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);
        ArgumentException.ThrowIfNullOrEmpty(scope);

        return await RequestTokenAsync(
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["scope"] = scope,
            },
            "refresh for scope",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Revokes a refresh token (RFC 7009). Best effort: a failure is logged, because the server-side session is removed
    /// either way.
    /// </summary>
    /// <param name="refreshToken">The refresh token.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);

        try
        {
            var configuration = await GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            var revocationEndpoint = configuration.RevocationEndpoint;
            if (string.IsNullOrEmpty(revocationEndpoint))
            {
                LogNoRevocationEndpoint(logger);
                return;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, revocationEndpoint)
            {
                Content = new FormUrlEncodedContent(WithClientCredentials(new Dictionary<string, string>
                {
                    ["token"] = refreshToken,
                    ["token_type_hint"] = "refresh_token",
                })),
            };
            using var response = await Options.Backchannel.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LogRevocationFailed(logger, (int)response.StatusCode, null);
            }
        }
        catch (HttpRequestException exception)
        {
            LogRevocationFailed(logger, 0, exception);
        }
    }

    private async Task<TokenResult?> RequestTokenAsync(Dictionary<string, string> form, string grant, CancellationToken cancellationToken)
    {
        var configuration = await GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(WithClientCredentials(form)),
        };

        try
        {
            using var response = await Options.Backchannel.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // The error body (error, error_description) is safe to log: it never carries a token.
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                LogTokenRequestRefused(logger, grant, (int)response.StatusCode, error);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken).ConfigureAwait(false);
            if (body?.AccessToken is null)
            {
                LogTokenRequestRefused(logger, grant, (int)response.StatusCode, "no access_token in the response");
                return null;
            }

            return new TokenResult(
                body.AccessToken,
                body.RefreshToken,
                body.IdToken,
                timeProvider.GetUtcNow().AddSeconds(body.ExpiresIn ?? 60));
        }
        catch (HttpRequestException exception)
        {
            LogTokenRequestFailed(logger, grant, exception);
            return null;
        }
    }

    private Dictionary<string, string> WithClientCredentials(Dictionary<string, string> form)
    {
        // client_secret_post, as verified against the realm in #48.
        form["client_id"] = Options.ClientId!;
        form["client_secret"] = Options.ClientSecret!;
        return form;
    }

    private async Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
    {
        var options = Options;
        return options.Configuration
            ?? await options.ConfigurationManager!.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "The identity provider refused the {Grant} request with status {StatusCode}: {Error}")]
    private static partial void LogTokenRequestRefused(ILogger logger, string grant, int statusCode, string error);

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "The {Grant} request to the identity provider failed.")]
    private static partial void LogTokenRequestFailed(ILogger logger, string grant, Exception exception);

    [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "Revoking the refresh token failed with status {StatusCode}.")]
    private static partial void LogRevocationFailed(ILogger logger, int statusCode, Exception? exception);

    [LoggerMessage(EventId = 23, Level = LogLevel.Information, Message = "The identity provider has no revocation endpoint; the refresh token expires on its own.")]
    private static partial void LogNoRevocationEndpoint(ILogger logger);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("id_token")] string? IdToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn);
}

/// <summary>Tokens returned by the token endpoint.</summary>
/// <param name="AccessToken">The access token.</param>
/// <param name="RefreshToken">The new refresh token, if the identity provider rotated it.</param>
/// <param name="IdToken">The new ID token, if any.</param>
/// <param name="ExpiresAt">When the access token expires.</param>
internal sealed record TokenResult(string AccessToken, string? RefreshToken, string? IdToken, DateTimeOffset ExpiresAt);
