using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Insights.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261204130951_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "alert_state",
            columns: table => new
            {
                alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                alert_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                rule_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                escalated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_alert_state", x => x.alert_id);
            });

        migrationBuilder.CreateTable(
            name: "alert_stats_daily",
            columns: table => new
            {
                day = table.Column<DateOnly>(type: "date", nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                raised = table.Column<int>(type: "integer", nullable: false),
                acknowledged = table.Column<int>(type: "integer", nullable: false),
                escalated = table.Column<int>(type: "integer", nullable: false),
                resolved = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_alert_stats_daily", x => new { x.day, x.severity });
            });

        migrationBuilder.CreateTable(
            name: "appointment_state",
            columns: table => new
            {
                appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                appointment_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                missed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_appointment_state", x => x.appointment_id);
            });

        migrationBuilder.CreateTable(
            name: "case_state",
            columns: table => new
            {
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                discharged_on = table.Column<DateOnly>(type: "date", nullable: true),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                readmitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_case_state", x => x.case_id);
            });

        migrationBuilder.CreateTable(
            name: "case_timeline",
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                summary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                care_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                observation_id = table.Column<Guid>(type: "uuid", nullable: true),
                alert_id = table.Column<Guid>(type: "uuid", nullable: true),
                task_id = table.Column<Guid>(type: "uuid", nullable: true),
                appointment_id = table.Column<Guid>(type: "uuid", nullable: true),
                notification_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_case_timeline", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "event_archive",
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                event_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                event_version = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: true),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_event_archive", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "milestone_state",
            columns: table => new
            {
                milestone_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                care_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                milestone_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                due_on = table.Column<DateOnly>(type: "date", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_milestone_state", x => x.milestone_id);
            });

        migrationBuilder.CreateTable(
            name: "projection_rebuilds",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                projection_version = table.Column<int>(type: "integer", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                replayed_events = table.Column<long>(type: "bigint", nullable: false),
                tail_events = table.Column<long>(type: "bigint", nullable: false),
                checksum_before = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                checksum_after = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_projection_rebuilds", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "task_state",
            columns: table => new
            {
                task_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                task_type_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                alert_id = table.Column<Guid>(type: "uuid", nullable: true),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                terms_set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                assignee_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_task_state", x => x.task_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_alert_state_case",
            table: "alert_state",
            column: "case_id");

        migrationBuilder.CreateIndex(
            name: "ix_alert_state_open",
            table: "alert_state",
            column: "severity",
            filter: "resolved_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_appointment_state_scheduled_at",
            table: "appointment_state",
            column: "scheduled_at");

        migrationBuilder.CreateIndex(
            name: "ix_case_state_status",
            table: "case_state",
            columns: new[] { "status", "discharged_on" });

        migrationBuilder.CreateIndex(
            name: "ix_case_timeline_case",
            table: "case_timeline",
            columns: new[] { "case_id", "occurred_at", "event_id" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "ix_event_archive_replay_order",
            table: "event_archive",
            columns: new[] { "occurred_at", "event_id" });

        migrationBuilder.CreateIndex(
            name: "ux_event_archive_position",
            table: "event_archive",
            column: "position",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_milestone_state_missed",
            table: "milestone_state",
            column: "case_id",
            filter: "status = 'Missed'");

        migrationBuilder.CreateIndex(
            name: "ix_projection_rebuilds_completed_at",
            table: "projection_rebuilds",
            column: "completed_at");

        migrationBuilder.CreateIndex(
            name: "ix_task_state_completed_at",
            table: "task_state",
            column: "completed_at",
            filter: "status = 'Completed'");

        migrationBuilder.CreateIndex(
            name: "ix_task_state_open",
            table: "task_state",
            columns: new[] { "assignee_user_id", "due_at" },
            filter: "status IN ('Open', 'InProgress', 'Deferred')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "alert_state");

        migrationBuilder.DropTable(
            name: "alert_stats_daily");

        migrationBuilder.DropTable(
            name: "appointment_state");

        migrationBuilder.DropTable(
            name: "case_state");

        migrationBuilder.DropTable(
            name: "case_timeline");

        migrationBuilder.DropTable(
            name: "event_archive");

        migrationBuilder.DropTable(
            name: "milestone_state");

        migrationBuilder.DropTable(
            name: "projection_rebuilds");

        migrationBuilder.DropTable(
            name: "task_state");
    }
}
