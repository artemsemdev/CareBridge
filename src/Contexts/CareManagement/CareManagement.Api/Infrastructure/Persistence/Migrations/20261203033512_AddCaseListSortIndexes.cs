using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareManagement.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261203033512_AddCaseListSortIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "status_rank",
            table: "cases",
            type: "integer",
            nullable: false,
            computedColumnSql: "CASE status WHEN 'Open' THEN 0 WHEN 'Active' THEN 1 WHEN 'OnHold' THEN 2 WHEN 'Readmitted' THEN 3 WHEN 'Closed' THEN 4 END",
            stored: true);

        migrationBuilder.CreateIndex(
            name: "ix_cases_opened_at_id",
            table: "cases",
            columns: new[] { "opened_at", "id" },
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_cases_status_rank_id",
            table: "cases",
            columns: new[] { "status_rank", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_cases_opened_at_id",
            table: "cases");

        migrationBuilder.DropIndex(
            name: "ix_cases_status_rank_id",
            table: "cases");

        migrationBuilder.DropColumn(
            name: "status_rank",
            table: "cases");
    }
}
