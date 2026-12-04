using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coordination.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261204003735_AddAppointments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "appointments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                duration_minutes = table.Column<int>(type: "integer", nullable: false),
                location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                milestone_id = table.Column<Guid>(type: "uuid", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                booked_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                missed_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                missed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                missed_reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                canceled_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                no_show_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                no_show_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_appointments", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_appointments_case_id_schedule",
            table: "appointments",
            columns: new[] { "case_id", "scheduled_at", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_appointments_schedule",
            table: "appointments",
            columns: new[] { "scheduled_at", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "appointments");
    }
}
