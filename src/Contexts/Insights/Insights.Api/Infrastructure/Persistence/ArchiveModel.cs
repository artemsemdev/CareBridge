using CareBridge.BuildingBlocks.Data;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Infrastructure.Persistence;

/// <summary>
/// One consumed integration event in <c>event_archive</c>: the append-only record insights owns, from which every
/// projection can be rebuilt. Its primary key, the event id, is what makes the projections idempotent: the consumer
/// inserts the event first and projects it only if the insert added a row.
/// </summary>
/// <param name="EventId">The event's id (the CloudEvents and Service Bus message id).</param>
/// <param name="Position">The archive's own sequence: the order events were archived in, with gaps for rolled-back attempts.</param>
/// <param name="EventType">The event's type, for example <c>carebridge.monitoring.alert-raised</c>.</param>
/// <param name="EventVersion">The event's version.</param>
/// <param name="OccurredAt">When the fact happened, by the producer's clock; the rebuild replays in this order.</param>
/// <param name="CaseId">The event's case, if any.</param>
/// <param name="Payload">The event as it arrived, in the contract's wire format (<c>jsonb</c>).</param>
/// <param name="ArchivedAt">When insights archived it.</param>
internal sealed record ArchivedEventRecord(
    Guid EventId,
    long Position,
    string EventType,
    int EventVersion,
    DateTimeOffset OccurredAt,
    Guid? CaseId,
    string Payload,
    DateTimeOffset ArchivedAt);

/// <summary>
/// One run of the projection rebuild in <c>projection_rebuilds</c>: the projection logic's version it built with, how
/// many events it replayed, and the checksums of the projections before and after the swap. The migrator reads the latest
/// row to decide whether the projections were built by the current logic.
/// </summary>
/// <param name="Id">The run.</param>
/// <param name="ProjectionVersion">The version of the projection logic (<see cref="Domain.Projections.ProjectionVersion"/>).</param>
/// <param name="StartedAt">When the run started.</param>
/// <param name="CompletedAt">When the swap committed.</param>
/// <param name="ReplayedEvents">The events replayed from the archive, the tail included.</param>
/// <param name="TailEvents">Of those, the events archived while the shadow tables were built.</param>
/// <param name="ChecksumBefore">The projections' checksum before the swap.</param>
/// <param name="ChecksumAfter">The projections' checksum after the swap.</param>
internal sealed record ProjectionRebuildRecord(
    Guid Id,
    int ProjectionVersion,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    long ReplayedEvents,
    long TailEvents,
    string ChecksumBefore,
    string ChecksumAfter);

/// <summary>Maps <c>event_archive</c> and <c>projection_rebuilds</c>: never swapped by a rebuild.</summary>
internal static class ArchiveModel
{
    /// <summary>The longest event type.</summary>
    public const int MaxEventTypeLength = 128;

    /// <summary>Maps the tables.</summary>
    /// <param name="modelBuilder">The model builder.</param>
    public static void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // Append-only and written with INSERT ... ON CONFLICT DO NOTHING, never updated: no audit columns, no row
        // version (ExcludeFromCareBridgeConventions), and the times are written in UTC by the consumer itself.
        modelBuilder.Entity<ArchivedEventRecord>(archive =>
        {
            archive.ToTable("event_archive");
            archive.HasKey(record => record.EventId);
            archive.Property(record => record.EventId).ValueGeneratedNever();
            archive.Property(record => record.Position).UseIdentityAlwaysColumn();
            archive.Property(record => record.EventType).HasMaxLength(MaxEventTypeLength);
            archive.Property(record => record.Payload).HasColumnType("jsonb");
            archive.HasIndex(record => record.Position).HasDatabaseName("ux_event_archive_position").IsUnique();
            archive.HasIndex(record => new { record.OccurredAt, record.EventId }).HasDatabaseName("ix_event_archive_replay_order");
        });
        modelBuilder.Entity<ArchivedEventRecord>().ExcludeFromCareBridgeConventions();

        modelBuilder.Entity<ProjectionRebuildRecord>(rebuilds =>
        {
            rebuilds.ToTable("projection_rebuilds");
            rebuilds.HasKey(record => record.Id);
            rebuilds.Property(record => record.Id).ValueGeneratedNever();
            rebuilds.Property(record => record.ChecksumBefore).HasMaxLength(64);
            rebuilds.Property(record => record.ChecksumAfter).HasMaxLength(64);
            rebuilds.HasIndex(record => record.CompletedAt).HasDatabaseName("ix_projection_rebuilds_completed_at");
        });
    }
}
