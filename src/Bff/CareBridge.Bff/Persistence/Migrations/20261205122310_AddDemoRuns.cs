using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareBridge.Bff.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205122310_AddDemoRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "demo_runs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                seed = table.Column<int>(type: "integer", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_demo_runs", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_demo_runs_completed_at",
            table: "demo_runs",
            column: "completed_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "demo_runs");
    }
}
