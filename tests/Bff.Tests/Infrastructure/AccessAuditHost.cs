using System.Collections.Concurrent;
using CareBridge.Bff.AccessAudit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A BFF whose access events go to a <see cref="RecordingAccessEventPublisher"/> instead of Service Bus (#85), with every
/// context the audited routes name routed to the echo API, and the audit context's route to check that it is not audited.
/// </summary>
public sealed class AccessAuditHost : BffHost
{
    /// <summary>Gets what the BFF published.</summary>
    internal RecordingAccessEventPublisher Published { get; } = new();

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["Bff:Contexts:coordination:Address"] = Echo.Address.ToString(),
        ["Bff:Contexts:insights:Address"] = Echo.Address.ToString(),
        ["Bff:Contexts:audit:Address"] = Echo.Address.ToString(),
    };

    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services)
    {
        services.RemoveAll<IAccessEventPublisher>();
        services.AddSingleton<IAccessEventPublisher>(Published);
    }
}

/// <summary>Records the access events the BFF publishes; a test waits for the ones of its own case.</summary>
internal sealed class RecordingAccessEventPublisher : IAccessEventPublisher
{
    private readonly ConcurrentQueue<AccessEvent> _events = new();

    /// <inheritdoc />
    public bool TryPublish(AccessEvent accessEvent)
    {
        _events.Enqueue(accessEvent);
        return true;
    }

    /// <summary>Gets the events of a case, in the order they were published.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The events.</returns>
    public IReadOnlyList<AccessEvent> Of(Guid caseId) => [.. _events.Where(published => published.Body.CaseId == caseId)];

    /// <summary>
    /// Waits until a case has at least <paramref name="count"/> events. The BFF publishes after it has proxied the response,
    /// so the event can come a moment after the browser has it.
    /// </summary>
    /// <param name="caseId">The case.</param>
    /// <param name="count">The number of events to wait for.</param>
    /// <returns>The case's events.</returns>
    public async Task<IReadOnlyList<AccessEvent>> WaitForAsync(Guid caseId, int count = 1)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (Of(caseId).Count < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
        }

        return Of(caseId);
    }
}
