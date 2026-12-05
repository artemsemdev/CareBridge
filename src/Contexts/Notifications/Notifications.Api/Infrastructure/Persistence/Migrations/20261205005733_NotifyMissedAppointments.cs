using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Api.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205005733_NotifyMissedAppointments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "alert_id",
            table: "notifications",
            newName: "source_id");

        migrationBuilder.AlterColumn<string>(
            name: "severity",
            table: "notifications",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(16)",
            oldMaxLength: 16);

        migrationBuilder.AlterColumn<string>(
            name: "alert_type",
            table: "notifications",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "source_id",
            table: "notifications",
            newName: "alert_id");

        migrationBuilder.AlterColumn<string>(
            name: "severity",
            table: "notifications",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(16)",
            oldMaxLength: 16,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "alert_type",
            table: "notifications",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32,
            oldNullable: true);
    }
}
