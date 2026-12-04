using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Infrastructure.Persistence;

/// <summary>
/// The projection tables, mapped once for both the live <see cref="InsightsDbContext"/> and the rebuild's shadow context
/// (<see cref="Projections.ShadowProjectionDbContext"/>), so a shadow table is the live table's exact twin: same columns,
/// same primary key and index names, in another schema. The rows are the Domain's immutable records; EF Core binds their
/// constructors, enums are stored as names, and the CareBridge conventions add the audit columns and the <c>xmin</c>
/// token, which the live consumer's optimistic concurrency relies on.
/// </summary>
/// <remarks>
/// <para>Indexes, each for a query:</para>
/// <list type="bullet">
///   <item><c>ix_case_timeline_case</c> (case, occurred_at desc, event_id desc): a case's timeline, newest first, with its
///   cursor; the category filter reads the same range.</item>
///   <item><c>ix_alert_state_open</c> (severity) where unresolved: the open-alert counts.</item>
///   <item><c>ix_task_state_open</c> (assignee, due_at) for open statuses: the workload and the overdue count.</item>
///   <item><c>ix_task_state_completed_at</c> (completed_at) where completed: the SLA compliance by day.</item>
///   <item><c>ix_milestone_state_missed</c> (case) where missed: the missed-milestone count and the risk proxy.</item>
///   <item><c>ix_case_state_status</c> (status, discharged_on): the active cases and the risk proxy's window.</item>
/// </list>
/// The other lookups are by primary key.
/// </remarks>
internal static class ProjectionModel
{
    /// <summary>The live projection tables, in the order a rebuild swaps them.</summary>
    public static IReadOnlyList<string> Tables { get; } =
    [
        "case_timeline", "case_state", "alert_state", "task_state", "milestone_state", "appointment_state", "alert_stats_daily",
    ];

    /// <summary>Maps the projection tables.</summary>
    /// <param name="modelBuilder">The model builder.</param>
    public static void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<TimelineEntry>(timeline =>
        {
            timeline.ToTable("case_timeline");
            timeline.HasKey(entry => entry.EventId);
            timeline.Property(entry => entry.EventId).ValueGeneratedNever();
            timeline.Property(entry => entry.Category).HasMaxLength(16);
            timeline.Property(entry => entry.EventType).HasMaxLength(TimelineEntry.MaxEventTypeLength);
            timeline.Property(entry => entry.Summary).HasMaxLength(TimelineEntry.MaxSummaryLength);
            timeline.Property(entry => entry.Severity).HasMaxLength(16);
            timeline.HasIndex(entry => new { entry.CaseId, entry.OccurredAt, entry.EventId })
                .HasDatabaseName("ix_case_timeline_case")
                .IsDescending(false, true, true);
        });

        modelBuilder.Entity<CaseState>(cases =>
        {
            cases.ToTable("case_state");
            cases.HasKey(state => state.CaseId);
            cases.Property(state => state.CaseId).ValueGeneratedNever();
            cases.Property(state => state.Status).HasMaxLength(16);
            cases.Ignore(state => state.IsActive);
            cases.HasIndex(state => new { state.Status, state.DischargedOn }).HasDatabaseName("ix_case_state_status");
        });

        modelBuilder.Entity<AlertState>(alerts =>
        {
            alerts.ToTable("alert_state");
            alerts.HasKey(state => state.AlertId);
            alerts.Property(state => state.AlertId).ValueGeneratedNever();
            alerts.Property(state => state.AlertType).HasMaxLength(32);
            alerts.Property(state => state.Severity).HasMaxLength(16);
            alerts.Property(state => state.RuleCode).HasMaxLength(128);
            alerts.Ignore(state => state.IsOpen);
            alerts.HasIndex(state => state.Severity).HasDatabaseName("ix_alert_state_open").HasFilter("resolved_at IS NULL");
            alerts.HasIndex(state => state.CaseId).HasDatabaseName("ix_alert_state_case");
        });

        modelBuilder.Entity<TaskState>(tasks =>
        {
            tasks.ToTable("task_state");
            tasks.HasKey(state => state.TaskId);
            tasks.Property(state => state.TaskId).ValueGeneratedNever();
            tasks.Property(state => state.TaskTypeCode).HasMaxLength(64);
            tasks.Property(state => state.Priority).HasMaxLength(16);
            tasks.Property(state => state.Status).HasMaxLength(16);
            tasks.Ignore(state => state.IsOpen);
            tasks.Ignore(state => state.CompletedOnTime);
            tasks.HasIndex(state => new { state.AssigneeUserId, state.DueAt })
                .HasDatabaseName("ix_task_state_open")
                .HasFilter("status IN ('Open', 'InProgress', 'Deferred')");
            tasks.HasIndex(state => state.CompletedAt).HasDatabaseName("ix_task_state_completed_at").HasFilter("status = 'Completed'");
        });

        modelBuilder.Entity<MilestoneState>(milestones =>
        {
            milestones.ToTable("milestone_state");
            milestones.HasKey(state => state.MilestoneId);
            milestones.Property(state => state.MilestoneId).ValueGeneratedNever();
            milestones.Property(state => state.MilestoneCode).HasMaxLength(64);
            milestones.Property(state => state.Status).HasMaxLength(16);
            milestones.HasIndex(state => state.CaseId).HasDatabaseName("ix_milestone_state_missed").HasFilter("status = 'Missed'");
        });

        modelBuilder.Entity<AppointmentState>(appointments =>
        {
            appointments.ToTable("appointment_state");
            appointments.HasKey(state => state.AppointmentId);
            appointments.Property(state => state.AppointmentId).ValueGeneratedNever();
            appointments.Property(state => state.AppointmentType).HasMaxLength(16);
            appointments.Property(state => state.Status).HasMaxLength(16);
            appointments.HasIndex(state => state.ScheduledAt).HasDatabaseName("ix_appointment_state_scheduled_at");
        });

        modelBuilder.Entity<AlertDayStats>(stats =>
        {
            stats.ToTable("alert_stats_daily");
            stats.HasKey(row => new { row.Day, row.Severity });
            stats.Property(row => row.Severity).HasMaxLength(16);
        });
    }
}
