using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareManagement.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203010110_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "cases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                hold_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                outcome = table.Column<string>(type: "text", nullable: true),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                discharge_date = table.Column<DateOnly>(type: "date", nullable: false),
                patient_ref = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                primary_diagnosis = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cases", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "care_plans",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                template_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                template_version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_care_plans", x => x.id);
                table.ForeignKey(
                    name: "fk_care_plans_cases_case_id",
                    column: x => x.case_id,
                    principalTable: "cases",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "milestones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                kind = table.Column<string>(type: "text", nullable: false),
                due_date = table.Column<DateOnly>(type: "date", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                became_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                skip_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                care_plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                position = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                completed_by_kind = table.Column<string>(type: "text", nullable: true),
                completed_by_reference_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_milestones", x => x.id);
                table.ForeignKey(
                    name: "fk_milestones_care_plans_care_plan_id",
                    column: x => x.care_plan_id,
                    principalTable: "care_plans",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_care_plans_case_id",
            table: "care_plans",
            column: "case_id");

        migrationBuilder.CreateIndex(
            name: "ix_cases_discharge_date_id",
            table: "cases",
            columns: new[] { "discharge_date", "id" },
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_cases_patient_ref",
            table: "cases",
            column: "patient_ref")
            .Annotation("Npgsql:IndexOperators", new[] { "text_pattern_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_cases_status_discharge_date_id",
            table: "cases",
            columns: new[] { "status", "discharge_date", "id" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "ix_milestones_care_plan_id_position",
            table: "milestones",
            columns: new[] { "care_plan_id", "position" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "milestones");

        migrationBuilder.DropTable(
            name: "care_plans");

        migrationBuilder.DropTable(
            name: "cases");
    }
}
