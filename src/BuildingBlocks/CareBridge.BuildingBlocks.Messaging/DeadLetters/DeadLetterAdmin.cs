using Azure.Core;
using CareBridge.BuildingBlocks.Data.Entra;
using JasperFx;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;
using Wolverine.Postgresql;

namespace CareBridge.BuildingBlocks.Messaging.DeadLetters;

/// <summary>
/// Inspects, replays and purges a context's dead letters in its own database (#92): the <c>wolverine_dead_letters</c>
/// table, where every dead letter of the context ends up. Handler failures land there directly (durable inbox), and the
/// native Service Bus dead-letter sub-queues of the context's subscriptions are drained into it by the running context
/// (<c>EnableDeadLetterQueueRecovery</c>). The <c>carebridge-dead-letters</c> tool (tools/DeadLetters) is its command line.
/// </summary>
/// <remarks>
/// <para>
/// It opens Wolverine's PostgreSQL message store on a Wolverine host that is built but never started, as the
/// migrator's message-store step does: no transport, no Service Bus connection and no handlers. So it adds no AMQP
/// connection to the namespace (the emulator allows ten), and it works whether the context runs or not.
/// </para>
/// <para>
/// <b>Replay</b> marks dead letters replayable. The running context's durability agent then moves them back into its
/// inbox for the subscription they came from, where the normal handler, the inbox de-duplication and the error policy
/// apply: a replayed message reaches only the context that failed it, never the topic's other subscribers.
/// <b>Purge</b> deletes them for good.
/// </para>
/// <para>
/// <b>No payloads.</b> <see cref="DeadLetterEntry"/> carries the metadata only (ids, types, the exception, times); the
/// message body never leaves the database through this type, so listing dead letters writes no PHI to a terminal or a log.
/// </para>
/// </remarks>
public sealed class DeadLetterAdmin : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly IHost _host;
    private readonly IDeadLetters _deadLetters;

    private DeadLetterAdmin(NpgsqlDataSource dataSource, IHost host)
    {
        _dataSource = dataSource;
        _host = host;
        _deadLetters = host.Services.GetRequiredService<IMessageStore>().DeadLetters;
    }

    /// <summary>
    /// Opens the dead letters of the database that <paramref name="connectionString"/> names. A connection string
    /// without a password signs in with Microsoft Entra ID through <paramref name="credential"/> (Azure, #60).
    /// </summary>
    /// <param name="connectionString">The context database, for example the dashboard's <c>care-management-db</c> connection string.</param>
    /// <param name="credential">Creates the credential for Microsoft Entra ID; called only when it is needed.</param>
    /// <param name="schema">The schema of Wolverine's tables (<see cref="CareBridgeMessagingOptions.Schema"/>).</param>
    /// <returns>The dead letters. Dispose it.</returns>
    public static DeadLetterAdmin Open(string connectionString, Func<TokenCredential> credential, string schema = CareBridgeMessagingOptions.DefaultSchema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        var dataSource = CareBridgeNpgsqlAuthentication.CreateDataSource(connectionString, credential);
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                DisableDefaults = true,
                ApplicationName = typeof(DeadLetterAdmin).Assembly.GetName().Name,
            });
            builder.UseWolverine(options =>
            {
                options.ServiceName = "carebridge-dead-letters";
                options.Discovery.DisableConventionalDiscovery();
                options.PersistMessagesWithPostgresql(dataSource, schema);
                options.AutoBuildMessageStorageOnStartup = AutoCreate.None;
            });

            return new DeadLetterAdmin(dataSource, builder.Build());
        }
        catch
        {
            dataSource.Dispose();
            throw;
        }
    }

    /// <summary>Lists dead letters, oldest first, without their payloads.</summary>
    /// <param name="filter">Which dead letters.</param>
    /// <param name="limit">The most to return.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The dead letters and how many match in all.</returns>
    public async Task<DeadLetterPage> ListAsync(DeadLetterFilter filter, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        var query = filter.ToQuery();
        query.PageSize = limit;
        query.PageNumber = 1;
        var results = await _deadLetters.QueryAsync(query, cancellationToken).ConfigureAwait(false);
        return new DeadLetterPage([.. results.Envelopes.Select(DeadLetterEntry.From)], results.TotalCount);
    }

    /// <summary>
    /// Marks the matching dead letters replayable: the running context moves them back into its inbox and handles them
    /// again.
    /// </summary>
    /// <param name="filter">Which dead letters; <see cref="DeadLetterFilter.IsEmpty"/> means all.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>How many were marked.</returns>
    public async Task<int> ReplayAsync(DeadLetterFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var result = await _deadLetters.ReplayMatchingAsync(filter.ToQuery(), cancellationToken).ConfigureAwait(false);
        return result.Affected ?? 0;
    }

    /// <summary>Deletes the matching dead letters for good.</summary>
    /// <param name="filter">Which dead letters; <see cref="DeadLetterFilter.IsEmpty"/> means all.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>How many were deleted.</returns>
    public async Task<int> PurgeAsync(DeadLetterFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var result = await _deadLetters.DiscardMatchingAsync(filter.ToQuery(), cancellationToken).ConfigureAwait(false);
        return result.Affected ?? 0;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _host.Dispose();
        await _dataSource.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Selects dead letters. Every criterion that is set must match; none set selects all.</summary>
/// <param name="Ids">The message ids (the Service Bus <c>MessageId</c>, the Wolverine envelope id).</param>
/// <param name="ExceptionType">The full name of the exception type, for example <c>Npgsql.PostgresException</c>.</param>
/// <param name="MessageType">The versioned message type, for example <c>carebridge.coordination.task-completed.v1</c>.</param>
public sealed record DeadLetterFilter(IReadOnlyList<Guid>? Ids = null, string? ExceptionType = null, string? MessageType = null)
{
    /// <summary>Gets a filter that selects every dead letter.</summary>
    public static DeadLetterFilter All { get; } = new();

    /// <summary>Gets a value indicating whether the filter selects every dead letter.</summary>
    public bool IsEmpty => (Ids is null || Ids.Count == 0) && string.IsNullOrEmpty(ExceptionType) && string.IsNullOrEmpty(MessageType);

    internal DeadLetterEnvelopeQuery ToQuery() => new()
    {
        MessageIds = Ids is { Count: > 0 } ? [.. Ids] : [],
        ExceptionType = ExceptionType,
        MessageType = MessageType,
    };
}

/// <summary>A page of dead letters.</summary>
/// <param name="Entries">The dead letters, oldest first.</param>
/// <param name="TotalCount">How many match in all.</param>
public sealed record DeadLetterPage(IReadOnlyList<DeadLetterEntry> Entries, int TotalCount);

/// <summary>A dead letter's metadata, without its payload.</summary>
/// <param name="Id">The message id.</param>
/// <param name="MessageType">The versioned message type.</param>
/// <param name="ReceivedAt">The listener it failed at: the topic subscription, as Wolverine's endpoint URI.</param>
/// <param name="Source">The service that sent it.</param>
/// <param name="ExceptionType">The full name of the last exception.</param>
/// <param name="ExceptionMessage">The last exception's message.</param>
/// <param name="SentAt">When it was sent.</param>
/// <param name="FailedAt">When it was dead-lettered, if Wolverine recorded it.</param>
/// <param name="ReplayCount">How often it was replayed and failed again.</param>
/// <param name="Replayable">Whether a replay is pending.</param>
public sealed record DeadLetterEntry(
    Guid Id,
    string MessageType,
    string ReceivedAt,
    string Source,
    string ExceptionType,
    string ExceptionMessage,
    DateTimeOffset SentAt,
    DateTimeOffset? FailedAt,
    int ReplayCount,
    bool Replayable)
{
    internal static DeadLetterEntry From(DeadLetterEnvelope envelope) => new(
        envelope.Id,
        envelope.MessageType,
        envelope.ReceivedAt,
        envelope.Source,
        envelope.ExceptionType,
        envelope.ExceptionMessage,
        envelope.SentAt,
        envelope.FailedAt,
        envelope.ReplayCount,
        envelope.Replayable);
}
