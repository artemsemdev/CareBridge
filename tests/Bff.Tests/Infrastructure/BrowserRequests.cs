using System.Net.Http.Json;
using CareBridge.Bff;

namespace Bff.Tests.Infrastructure;

/// <summary>Requests as the SPA sends them.</summary>
public static class BrowserRequests
{
    /// <summary>Sends an API or BFF request with the <c>X-CSRF: 1</c> header, as the SPA's fetch wrapper does.</summary>
    /// <param name="browser">The browser.</param>
    /// <param name="method">The method.</param>
    /// <param name="path">The path and query.</param>
    /// <param name="content">The body, if any.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> SendApiAsync(this HttpClient browser, HttpMethod method, string path, HttpContent? content = null)
    {
        ArgumentNullException.ThrowIfNull(browser);

        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = content };
        request.Headers.Add(BffPaths.CsrfHeader, BffPaths.CsrfHeaderValue);
        return await browser.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Sends <c>GET</c> with <c>X-CSRF: 1</c>.</summary>
    /// <param name="browser">The browser.</param>
    /// <param name="path">The path and query.</param>
    /// <returns>The response.</returns>
    public static Task<HttpResponseMessage> GetApiAsync(this HttpClient browser, string path) =>
        browser.SendApiAsync(HttpMethod.Get, path);

    /// <summary>Reads what the echo API received.</summary>
    /// <param name="response">A proxied response.</param>
    /// <returns>The echo.</returns>
    public static async Task<EchoResponse> ReadEchoAsync(this HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        return (await response.Content.ReadFromJsonAsync<EchoResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
    }
}
