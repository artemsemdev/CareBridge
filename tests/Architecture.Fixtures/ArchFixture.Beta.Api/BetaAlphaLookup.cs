namespace ArchFixture.Beta.Api;

/// <summary>
/// VIOLATION (synchronous call): looks a widget up in the other context over HTTP inside a handler, as the v0.6 Care Plan
/// Service looked alerts up (F9), instead of learning about it from the other context's integration events.
/// </summary>
public sealed class BetaAlphaLookup(HttpClient alpha)
{
    public Task<string> FindWidgetAsync(Guid widgetId, CancellationToken cancellationToken) =>
        alpha.GetStringAsync(new Uri($"/api/v1/widgets/{widgetId}", UriKind.Relative), cancellationToken);
}
