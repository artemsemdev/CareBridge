using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audit.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261204131416_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "audit_records",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sequence = table.Column<long>(type: "bigint", nullable: false),
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                event_version = table.Column<int>(type: "integer", nullable: false),
                source = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                subject_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: true),
                actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                hash_version = table.Column<int>(type: "integer", nullable: false),
                previous_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit_records", x => x.id);
                table.CheckConstraint("ck_audit_records_hash_hex", "hash ~ '^[0-9a-f]{64}$' AND previous_hash ~ '^[0-9a-f]{64}$'");
                table.CheckConstraint("ck_audit_records_sequence_positive", "sequence > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_actor",
            table: "audit_records",
            columns: new[] { "actor_user_id", "occurred_at", "sequence" },
            descending: new[] { false, true, true },
            filter: "actor_user_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_case",
            table: "audit_records",
            columns: new[] { "case_id", "occurred_at", "sequence" },
            descending: new[] { false, true, true },
            filter: "case_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_event_type",
            table: "audit_records",
            columns: new[] { "event_type", "occurred_at", "sequence" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_occurred_at",
            table: "audit_records",
            columns: new[] { "occurred_at", "sequence" },
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_subject",
            table: "audit_records",
            columns: new[] { "subject_id", "occurred_at", "sequence" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "ux_audit_records_event_id",
            table: "audit_records",
            column: "event_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_audit_records_sequence",
            table: "audit_records",
            column: "sequence",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit_records");
    }
}
