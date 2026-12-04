using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CareBridge.Bff.Live;

/// <summary>
/// The live hub at <see cref="BffPaths.LiveHub"/> (#81): server-to-client pushes of PHI-free ids when an alert, a task
/// or a notification changes, so the SPA re-reads through the APIs. It needs the BFF session (the cookie), like every
/// <c>/bff</c> endpoint. It has no hub methods: a client can neither invoke anything nor send to a group, and a call
/// fails as an unknown method.
/// </summary>
[Authorize]
public sealed class LiveHub : Hub
{
    /// <summary>Puts the connection in its user's groups (<see cref="LiveGroups.For"/>).</summary>
    /// <returns>A task.</returns>
    public override async Task OnConnectedAsync()
    {
        foreach (var group in LiveGroups.For(Context.User ?? new()))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted).ConfigureAwait(false);
        }

        await base.OnConnectedAsync().ConfigureAwait(false);
    }
}
