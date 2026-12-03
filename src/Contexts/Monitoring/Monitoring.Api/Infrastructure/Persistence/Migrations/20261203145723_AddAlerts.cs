using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitoring.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203145723_AddAlerts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "alerts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                rule_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                rule_version = table.Column<int>(type: "integer", nullable: true),
                observation_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                observation_id = table.Column<Guid>(type: "uuid", nullable: true),
                evidence = table.Column<string>(type: "jsonb", nullable: true),
                observation_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                repeat_count = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                acknowledged_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolved_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                resolution_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                escalated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deduplication_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                severity_rank = table.Column<int>(type: "integer", nullable: false, computedColumnSql: "CASE severity WHEN 'Low' THEN 0 WHEN 'Medium' THEN 1 WHEN 'High' THEN 2 WHEN 'Critical' THEN 3 END", stored: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_alerts", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_alerts_case_id_rule_id",
            table: "alerts",
            columns: new[] { "case_id", "rule_id" });

        migrationBuilder.CreateIndex(
            name: "ix_alerts_status_severity",
            table: "alerts",
            columns: new[] { "status", "severity" });

        migrationBuilder.CreateIndex(
            name: "ix_alerts_triage",
            table: "alerts",
            columns: new[] { "severity_rank", "raised_at", "id" },
            descending: new[] { true, false, false });

        migrationBuilder.CreateIndex(
            name: "ux_alerts_case_id_deduplication_key",
            table: "alerts",
            columns: new[] { "case_id", "deduplication_key" },
            unique: true,
            filter: "deduplication_key IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_alerts_milestone_id",
            table: "alerts",
            column: "milestone_id",
            unique: true,
            filter: "milestone_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "alerts");
    }
}
