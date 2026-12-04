using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coordination.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203230734_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "care_tasks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                alert_id = table.Column<Guid>(type: "uuid", nullable: true),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                assignee_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deferred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                canceled_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                priority_rank = table.Column<int>(type: "integer", nullable: false, computedColumnSql: "CASE priority WHEN 'Low' THEN 0 WHEN 'Medium' THEN 1 WHEN 'High' THEN 2 WHEN 'Urgent' THEN 3 END", stored: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_care_tasks", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_care_tasks_assignee_id_status",
            table: "care_tasks",
            columns: new[] { "assignee_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_care_tasks_case_id",
            table: "care_tasks",
            column: "case_id");

        migrationBuilder.CreateIndex(
            name: "ix_care_tasks_queue",
            table: "care_tasks",
            columns: new[] { "due_at", "priority_rank", "id" },
            descending: new[] { false, true, false });

        migrationBuilder.CreateIndex(
            name: "ix_care_tasks_status_due_at",
            table: "care_tasks",
            columns: new[] { "status", "due_at" });

        migrationBuilder.CreateIndex(
            name: "ux_care_tasks_alert_id",
            table: "care_tasks",
            column: "alert_id",
            unique: true,
            filter: "alert_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "care_tasks");
    }
}
