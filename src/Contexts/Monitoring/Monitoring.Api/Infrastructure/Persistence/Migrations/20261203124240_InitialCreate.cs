using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monitoring.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203124240_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "observations",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                value = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                source = table.Column<string>(type: "text", nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_observations", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_observations_case_id_code_effective_at_id",
            table: "observations",
            columns: new[] { "case_id", "code", "effective_at", "id" },
            descending: new[] { false, false, true, true });

        migrationBuilder.CreateIndex(
            name: "ix_observations_case_id_effective_at_id",
            table: "observations",
            columns: new[] { "case_id", "effective_at", "id" },
            descending: new[] { false, true, true });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "observations");
    }
}
