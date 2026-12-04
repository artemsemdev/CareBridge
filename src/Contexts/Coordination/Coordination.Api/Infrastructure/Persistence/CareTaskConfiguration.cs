using System.Globalization;
using System.Text;
using CareBridge.BuildingBlocks.Data.Conventions;
using Coordination.Domain.CareTasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coordination.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="CareTask"/> to the <c>care_tasks</c> table. The aggregate stays persistence-free: EF Core binds its
/// private constructor and properties, enums are stored as their names (CareBridge conventions), and the audit columns and
/// the <c>xmin</c> token (the task's ETag) are shadow properties.
/// </summary>
/// <remarks>
/// <para>Indexes, each for a query:</para>
/// <list type="bullet">
///   <item><c>ux_care_tasks_alert_id</c>, unique where set: one task per monitoring alert, however often and however
///   concurrently <c>alert-raised</c> is delivered. Of two racing deliveries one commits; the other's save fails and its
///   retry finds the task.</item>
///   <item><c>ix_care_tasks_queue</c>: the work-queue order of the task list, the earliest due first, then the most urgent
///   (the generated column <c>priority_rank</c>, descending), then the id.</item>
///   <item><c>ix_care_tasks_assignee_id_status</c>: "my tasks" and the summary of one assignee.</item>
///   <item><c>ix_care_tasks_case_id</c>: a case's tasks.</item>
///   <item><c>ix_care_tasks_status_due_at</c>: the counters of <c>GET /api/v1/tasks:summarize</c> and the overdue filter.</item>
/// </list>
/// </remarks>
internal sealed class CareTaskConfiguration : IEntityTypeConfiguration<CareTask>
{
    /// <summary>The shadow property of the generated <c>priority_rank</c> column.</summary>
    public const string PriorityRankProperty = "PriorityRank";

    /// <summary>
    /// Gets the SQL of the generated column <c>care_tasks.priority_rank</c>: the position of the priority in
    /// <see cref="TaskPriority"/>, from Low (0) to Urgent (3), over the names as they are stored.
    /// </summary>
    public static string PriorityRankSql
    {
        get
        {
            var sql = new StringBuilder("CASE priority");
            foreach (var priority in Enum.GetValues<TaskPriority>())
            {
                sql.Append(CultureInfo.InvariantCulture, $" WHEN '{priority}' THEN {(int)priority}");
            }

            return sql.Append(" END").ToString();
        }
    }

    public void Configure(EntityTypeBuilder<CareTask> builder)
    {
        builder.ToTable("care_tasks");

        builder.HasKey(task => task.Id);
        builder.Property(task => task.Id).ValueGeneratedNever();
        builder.Property(task => task.CaseId);
        builder.Property(task => task.Type).HasMaxLength(32);
        builder.Property(task => task.Title).HasMaxLength(CareTask.MaxTitleLength);
        builder.Property(task => task.Description).HasMaxLength(CareTask.MaxDescriptionLength);
        builder.Property(task => task.Priority).HasMaxLength(16);
        builder.Property(task => task.Status).HasMaxLength(16);
        builder.Property(task => task.AlertId);
        builder.Property(task => task.MilestoneId);
        builder.Property(task => task.AssigneeId).HasMaxLength(CareTask.MaxAssigneeLength);
        builder.Property(task => task.AssignedAt);
        builder.Property(task => task.DueAt);
        builder.Property(task => task.OpenedAt);
        builder.Property(task => task.StartedAt);
        builder.Property(task => task.DeferredAt);
        builder.Property(task => task.CompletedAt);
        builder.Property(task => task.CompletedBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(task => task.CanceledAt);
        builder.Property(task => task.CanceledBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Ignore(task => task.DomainEvents);
        builder.Ignore(task => task.IsClosed);

        builder.Property<int>(PriorityRankProperty)
            .HasComputedColumnSql(PriorityRankSql, stored: true);

        builder.HasIndex(task => task.AlertId)
            .HasDatabaseName("ux_care_tasks_alert_id")
            .IsUnique()
            .HasFilter("alert_id IS NOT NULL");
        builder.HasIndex(nameof(CareTask.DueAt), PriorityRankProperty, nameof(CareTask.Id))
            .HasDatabaseName("ix_care_tasks_queue")
            .IsDescending(false, true, false);
        builder.HasIndex(task => new { task.AssigneeId, task.Status })
            .HasDatabaseName("ix_care_tasks_assignee_id_status");
        builder.HasIndex(task => task.CaseId)
            .HasDatabaseName("ix_care_tasks_case_id");
        builder.HasIndex(task => new { task.Status, task.DueAt })
            .HasDatabaseName("ix_care_tasks_status_due_at");
    }
}
