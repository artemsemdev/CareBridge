using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using Microsoft.Net.Http.Headers;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Alerts;

namespace Monitoring.Api.Features.BatchAcknowledgeAlerts;

/// <summary>
/// Acknowledges the items of a batch one after the other, each in a DI scope of its own: its own context, its own outbox
/// and its own transaction (<see cref="AlertCommandRunner"/>). A failed item leaves nothing staged behind that a later
/// item's commit could publish, and an item that succeeded stays acknowledged whatever happens to the next.
/// </summary>
/// <param name="scopes">Creates the scope of each item.</param>
internal sealed class BatchAcknowledgeAlertsHandler(IServiceScopeFactory scopes)
{
    public async Task<BatchAcknowledgeAlertsResponse> HandleAsync(BatchAcknowledgeAlertsRequest request, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        var results = new List<BatchAcknowledgeAlertResult>(request.Items!.Count);
        foreach (var item in request.Items!)
        {
            var id = item.Id!.Value;
            var expected = EntityTagHeaderValue.Parse(item.Etag!);

            await using var scope = scopes.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<AlertCommandRunner>().RunAsync(
                id,
                AlertAction.Acknowledge,
                current => expected.Compare(EntityTagHeaderValue.Parse(current), useStrongComparison: true) ? IfMatchResult.Matched : IfMatchResult.Failed,
                (alert, now) => alert.Acknowledge(actor, now),
                cancellationToken);
            results.Add(BatchAcknowledgeAlertResult.From(id, outcome));
        }

        return new BatchAcknowledgeAlertsResponse(results);
    }
}

/// <summary>The response of <c>POST /api/v1/alerts:batchAcknowledge</c>.</summary>
/// <param name="Results">One result per item, in request order.</param>
internal sealed record BatchAcknowledgeAlertsResponse(
    [property: Description("One result per item, in request order.")]
    IReadOnlyList<BatchAcknowledgeAlertResult> Results);

/// <summary>What happened to one item of a batch acknowledge.</summary>
/// <param name="Id">The alert id.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Etag">The alert's version now.</param>
/// <param name="Alert">The acknowledged alert.</param>
/// <param name="Detail">Why the item was not acknowledged.</param>
internal sealed record BatchAcknowledgeAlertResult(
    Guid Id,
    [property: Description("acknowledged; notFound; preconditionFailed (the alert changed since it was read, like a 412); conflict (acknowledged or resolved already, like a 409).")]
    BatchAcknowledgeOutcome Outcome,
    [property: Description("The alert's version now: the new one when acknowledged, the current one for preconditionFailed and conflict. Absent for notFound.")]
    string? Etag,
    [property: Description("The alert after the acknowledgement. Present only when acknowledged.")]
    AlertResponse? Alert,
    [property: Description("Why the item was not acknowledged, a sentence for the user. Absent when acknowledged.")]
    string? Detail)
{
    /// <summary>Maps the result of one item.</summary>
    /// <param name="id">The alert id.</param>
    /// <param name="result">What the runner did.</param>
    /// <returns>The item's result.</returns>
    public static BatchAcknowledgeAlertResult From(Guid id, AlertCommandResult result) => result switch
    {
        AlertCommandResult.Changed changed =>
            new(id, BatchAcknowledgeOutcome.Acknowledged, changed.Alert.Etag, changed.Alert, null),
        AlertCommandResult.NotFound =>
            new(id, BatchAcknowledgeOutcome.NotFound, null, null, $"Alert {id} does not exist."),
        AlertCommandResult.Stale stale =>
            new(id, BatchAcknowledgeOutcome.PreconditionFailed, stale.CurrentEntityTag, null, $"Alert {id} changed since it was read. Read it again and repeat the change if it still applies."),
        AlertCommandResult.Refused refused =>
            new(id, BatchAcknowledgeOutcome.Conflict, refused.CurrentEntityTag, null, DomainProblems.Describe(refused.Error)),

        // Every item has an etag, so the runner never answers PreconditionRequired.
        _ => throw new InvalidOperationException($"Unexpected alert command result {result.GetType().Name}."),
    };
}

/// <summary>The outcome of one item of a batch acknowledge.</summary>
internal enum BatchAcknowledgeOutcome
{
    /// <summary>The alert was acknowledged.</summary>
    Acknowledged,

    /// <summary>The alert does not exist.</summary>
    NotFound,

    /// <summary>The etag is not the alert's current version.</summary>
    PreconditionFailed,

    /// <summary>The alert's status does not allow it: acknowledged or resolved already.</summary>
    Conflict,
}
