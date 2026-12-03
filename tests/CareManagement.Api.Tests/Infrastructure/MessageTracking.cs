using CareBridge.BuildingBlocks.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine.Tracking;

namespace CareManagement.Api.Tests.Infrastructure;

/// <summary>
/// Wolverine's message tracking on the API host: what a request, a scheduler run or a handled message sent through the
/// outbox. The Service Bus transport is stubbed (<see cref="CareManagementApiFactory"/>), so "sent" means committed to the
/// outbox and handed to the stub; CareManagement.Integration.Tests checks the broker.
/// </summary>
internal static class MessageTracking
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Runs <paramref name="action"/> and waits until the messaging activity it started has finished.</summary>
    /// <typeparam name="T">The action's result.</typeparam>
    /// <param name="factory">The API.</param>
    /// <param name="action">What to do: an HTTP call, a scheduler run.</param>
    /// <returns>The action's result and the tracked session.</returns>
    public static async Task<(T Result, ITrackedSession Session)> TrackAsync<T>(this CareManagementApiFactory factory, Func<Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(action);

        var result = default(T)!;
        var session = await factory.Services.GetRequiredService<IHost>()
            .TrackActivity(Timeout)
            .ExecuteAndWaitAsync((Func<Wolverine.IMessageContext, Task>)(async _ => result = await action()));
        return (result, session);
    }

    /// <summary>Handles <paramref name="message"/> as if it had arrived from the broker, and waits for what it sent.</summary>
    /// <param name="factory">The API.</param>
    /// <param name="message">The event.</param>
    /// <returns>The tracked session.</returns>
    public static Task<ITrackedSession> HandleAsync(this CareManagementApiFactory factory, object message)
    {
        ArgumentNullException.ThrowIfNull(factory);

        return factory.Services.GetRequiredService<IHost>()
            .TrackActivity(Timeout)
            .ExecuteAndWaitAsync((Func<Wolverine.IMessageContext, Task>)(context => context.InvokeAsync(message)));
    }

    /// <summary>Gets the integration events of one type that the session sent.</summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="session">The session.</param>
    /// <returns>The events, in order.</returns>
    public static IReadOnlyList<TEvent> SentEvents<TEvent>(this ITrackedSession session)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(session);
        return [.. session.Sent.MessagesOf<TEvent>()];
    }

    /// <summary>Gets every integration event the session sent.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The events, in order.</returns>
    public static IReadOnlyList<IIntegrationEvent> SentEvents(this ITrackedSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return [.. session.Sent.AllMessages().OfType<IIntegrationEvent>()];
    }
}
