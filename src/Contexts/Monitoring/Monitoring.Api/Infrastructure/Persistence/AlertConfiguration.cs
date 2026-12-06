using System.Globalization;
using System.Text;
using System.Text.Json;
using CareBridge.BuildingBlocks.Data.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Alert"/> to the <c>alerts</c> table. The aggregate stays persistence-free: EF Core binds its private
/// constructor and properties, enums are stored as their names (CareBridge conventions), the hit observations as a
/// <c>uuid[]</c>, the evidence as <c>jsonb</c>, and the audit columns and the <c>xmin</c> token (the alert's ETag) are
/// shadow properties.
/// </summary>
/// <remarks>
/// <para>Indexes, each for a query:</para>
/// <list type="bullet">
///   <item><c>ux_alerts_case_id_deduplication_key</c>, unique where the key is set: at most one alert per case absorbs
///   the hits of a rule (<see cref="Alert.DeduplicationKey"/>), so two evaluations that race to raise one cannot both
///   commit; the loser's transaction fails and its retry finds the winner's alert.</item>
///   <item><c>ux_alerts_milestone_id</c>, unique where set: one alert per missed milestone, however often care-management's
///   event is delivered (#71).</item>
///   <item><c>ix_alerts_triage</c>: the triage order of the alert list, severity first (the generated column
///   <c>severity_rank</c>, most severe first), then the oldest raised, then the id.</item>
///   <item><c>ix_alerts_case_id_rule_id</c>: a case's alerts of a rule, which de-duplication reads for every hit.</item>
///   <item><c>ix_alerts_status_severity</c>: the counts of <c>GET /api/v1/alerts:summarize</c>.</item>
/// </list>
/// </remarks>
internal sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    /// <summary>The shadow property of the generated <c>severity_rank</c> column.</summary>
    public const string SeverityRankProperty = "SeverityRank";

    /// <summary>The longest rule id (<c>RuleDocument.MaxIdLength</c>).</summary>
    public const int RuleIdMaxLength = 64;

    private static readonly JsonSerializerOptions EvidenceJson = new(JsonSerializerDefaults.Web);

    /// <summary>Gets the evidence as JSON text, for the <c>jsonb</c> column.</summary>
    public static ValueConverter<AlertEvidence?, string> EvidenceConverter { get; } = new(
        evidence => JsonSerializer.Serialize(evidence, EvidenceJson),
        json => ReadEvidence(json));

    /// <summary>
    /// Gets the SQL of the generated column <c>alerts.severity_rank</c>: the position of the severity in
    /// <see cref="Severity"/>, from Low (0) to Critical (3), over the names as they are stored.
    /// </summary>
    public static string SeverityRankSql
    {
        get
        {
            var sql = new StringBuilder("CASE severity");
            foreach (var severity in Enum.GetValues<Severity>())
            {
                sql.Append(CultureInfo.InvariantCulture, $" WHEN '{severity}' THEN {(int)severity}");
            }

            return sql.Append(" END").ToString();
        }
    }

    private static AlertEvidence ReadEvidence(string json) =>
        JsonSerializer.Deserialize<AlertEvidence>(json, EvidenceJson)
            ?? throw new InvalidOperationException("A stored alert evidence is empty.");

    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.ToTable("alerts");

        builder.HasKey(alert => alert.Id);
        builder.Property(alert => alert.Id).ValueGeneratedNever();
        builder.Property(alert => alert.CaseId);
        builder.Property(alert => alert.Type).HasMaxLength(32);
        builder.Property(alert => alert.Severity).HasMaxLength(16);
        builder.Property(alert => alert.Status).HasMaxLength(16);
        builder.Property(alert => alert.Title).HasMaxLength(Alert.MaxTitleLength);
        builder.Property(alert => alert.Description).HasMaxLength(Alert.MaxDescriptionLength);
        builder.Property(alert => alert.RuleId).HasMaxLength(RuleIdMaxLength);
        builder.Property(alert => alert.RuleVersion);
        builder.Property(alert => alert.ObservationCode).HasMaxLength(ObservationConfiguration.CodeMaxLength);
        builder.Property(alert => alert.ObservationId);
        builder.Property(alert => alert.Evidence)
            .HasConversion(EvidenceConverter, new ValueComparer<AlertEvidence?>(
                (left, right) => ReferenceEquals(left, right),
                evidence => evidence == null ? 0 : evidence.GetHashCode(),
                evidence => evidence))
            .HasColumnType("jsonb");
        builder.PrimitiveCollection(alert => alert.ObservationIds)
            .HasField("_observationIds")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasColumnName("observation_ids");
        builder.Property(alert => alert.MilestoneId);
        builder.Property(alert => alert.RaisedAt);
        builder.Property(alert => alert.LastOccurredAt);
        builder.Property(alert => alert.RepeatCount);
        builder.Property(alert => alert.AcknowledgedAt);
        builder.Property(alert => alert.AcknowledgedBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(alert => alert.ResolvedAt);
        builder.Property(alert => alert.ResolvedBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(alert => alert.ResolutionNote).HasMaxLength(ResolutionNote.MaxLength);
        builder.Property(alert => alert.EscalatedAt);
        builder.Property(alert => alert.DeduplicationKey).HasMaxLength(RuleIdMaxLength);
        builder.Ignore(alert => alert.DomainEvents);
        builder.Ignore(alert => alert.IsResolved);
        builder.Ignore(alert => alert.EffectiveAt);

        builder.Property<int>(SeverityRankProperty)
            .HasComputedColumnSql(SeverityRankSql, stored: true);

        builder.HasIndex(alert => new { alert.CaseId, alert.DeduplicationKey })
            .HasDatabaseName("ux_alerts_case_id_deduplication_key")
            .IsUnique()
            .HasFilter("deduplication_key IS NOT NULL");
        builder.HasIndex(alert => alert.MilestoneId)
            .HasDatabaseName("ux_alerts_milestone_id")
            .IsUnique()
            .HasFilter("milestone_id IS NOT NULL");
        builder.HasIndex(SeverityRankProperty, nameof(Alert.RaisedAt), nameof(Alert.Id))
            .HasDatabaseName("ix_alerts_triage")
            .IsDescending(true, false, false);
        builder.HasIndex(alert => new { alert.CaseId, alert.RuleId })
            .HasDatabaseName("ix_alerts_case_id_rule_id");
        builder.HasIndex(alert => new { alert.Status, alert.Severity })
            .HasDatabaseName("ix_alerts_status_severity");
    }
}
