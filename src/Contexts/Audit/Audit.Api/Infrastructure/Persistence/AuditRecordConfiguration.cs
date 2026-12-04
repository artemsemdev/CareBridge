using Audit.Domain.Chain;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audit.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="AuditRecord"/> to <c>audit_records</c>: one row per audited event, the payload as <c>jsonb</c>, unique
/// event ids (idempotency) and unique sequence numbers (one chain, never a fork), and the indexes the auditor's filters
/// use. The table is append-only for the API's role (<see cref="AppendOnlyAccess"/>).
/// </summary>
internal sealed class AuditRecordConfiguration : IEntityTypeConfiguration<AuditRecord>
{
    /// <summary>The table name.</summary>
    public const string TableName = "audit_records";

    public void Configure(EntityTypeBuilder<AuditRecord> builder)
    {
        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint("ck_audit_records_sequence_positive", "sequence > 0");
            table.HasCheckConstraint("ck_audit_records_hash_hex", "hash ~ '^[0-9a-f]{64}$' AND previous_hash ~ '^[0-9a-f]{64}$'");
        });

        // No concurrency token and no created/updated columns: a record never changes, and its own columns say when it
        // was recorded. The instants are still stored in UTC.
        builder.ExcludeFromCareBridgeConventions();
        var utc = new UtcDateTimeOffsetConverter();

        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedNever();
        builder.Property(record => record.Sequence).ValueGeneratedNever();
        builder.Property(record => record.EventId);
        builder.Property(record => record.EventType).HasMaxLength(AuditEntry.MaxEventTypeLength);
        builder.Property(record => record.EventVersion);
        builder.Property(record => record.Source).HasMaxLength(AuditEntry.MaxEventTypeLength);
        builder.Property(record => record.OccurredAt).HasConversion(utc);
        builder.Property(record => record.RecordedAt).HasConversion(utc);
        builder.Property(record => record.SubjectType).HasMaxLength(AuditEntry.MaxSubjectTypeLength);
        builder.Property(record => record.SubjectId);
        builder.Property(record => record.CaseId);
        builder.Property(record => record.ActorUserId);
        builder.Property(record => record.TraceId).HasMaxLength(32);
        builder.Property(record => record.Payload).HasColumnType("jsonb");
        builder.Property(record => record.HashVersion);
        builder.Property(record => record.PreviousHash).HasMaxLength(AuditRecordHash.HexLength).IsFixedLength();
        builder.Property(record => record.Hash).HasMaxLength(AuditRecordHash.HexLength).IsFixedLength();
        builder.Ignore(record => record.AsHead);

        builder.HasIndex(record => record.Sequence).HasDatabaseName("ux_audit_records_sequence").IsUnique();
        builder.HasIndex(record => record.EventId).HasDatabaseName("ux_audit_records_event_id").IsUnique();

        // The listing's order (occurred_at desc, sequence desc), overall and per filter: a case's trail, an actor's
        // records, an event type's, a subject's. The export reads a case's trail in sequence order from the case index.
        builder.HasIndex(record => new { record.OccurredAt, record.Sequence })
            .HasDatabaseName("ix_audit_records_occurred_at")
            .IsDescending(true, true);
        builder.HasIndex(record => new { record.CaseId, record.OccurredAt, record.Sequence })
            .HasDatabaseName("ix_audit_records_case")
            .IsDescending(false, true, true)
            .HasFilter("case_id IS NOT NULL");
        builder.HasIndex(record => new { record.ActorUserId, record.OccurredAt, record.Sequence })
            .HasDatabaseName("ix_audit_records_actor")
            .IsDescending(false, true, true)
            .HasFilter("actor_user_id IS NOT NULL");
        builder.HasIndex(record => new { record.EventType, record.OccurredAt, record.Sequence })
            .HasDatabaseName("ix_audit_records_event_type")
            .IsDescending(false, true, true);
        builder.HasIndex(record => new { record.SubjectId, record.OccurredAt, record.Sequence })
            .HasDatabaseName("ix_audit_records_subject")
            .IsDescending(false, true, true);
    }
}
