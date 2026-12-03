using System.Net;
using System.Net.Http.Headers;

namespace CareBridge.DeviceSimulator.Identity;

/// <summary>
/// Puts the simulator's own access token on every request to the monitoring API (<c>Authorization: Bearer</c>). It sits
/// inside the standard resilience handler, so every attempt carries a valid token; a <c>401</c> drops the cached token,
/// so the next attempt gets a new one.
/// </summary>
/// <param name="tokens">The token client.</param>
internal sealed class ClientCredentialsHandler(ClientCredentialsTokenClient tokens) : DelegatingHandler
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetTokenAsync(cancellationToken));
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            tokens.Invalidate();
        }

        return response;
    }
}
