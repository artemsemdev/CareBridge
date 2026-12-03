using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareManagement.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203023226_AddOpenMilestoneDueDateIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_milestones_open_due_date",
            table: "milestones",
            column: "due_date",
            filter: "status IN ('Pending', 'Due')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_milestones_open_due_date",
            table: "milestones");
    }
}
