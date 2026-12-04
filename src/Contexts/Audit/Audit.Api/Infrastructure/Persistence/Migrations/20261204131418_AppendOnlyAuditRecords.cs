using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audit.Api.Infrastructure.Persistence.Migrations;

/// <summary>
/// Makes <c>audit_records</c> append-only for the API: creates the group role <c>carebridge_audit_writer</c> and grants
/// it <c>SELECT</c> and <c>INSERT</c> on the table and nothing else, with every right of PUBLIC revoked. The migrator
/// connects as the owner and keeps every right; the API connects as a member of the role (AppendOnlyAccess,
/// docs/architecture/audit-log.md, section 2). The SQL is written out here, not taken from AppendOnlyAccess, so the
/// migration stays what it was when it was applied; a test checks that the two agree.
/// </summary>
public partial class _20261204131418_AppendOnlyAuditRecords : Migration
{
    /// <summary>The role, created unless it exists (roles are cluster-wide; another database may have created it).</summary>
    internal const string CreateWriterRole =
        """
        DO $$
        BEGIN
            IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'carebridge_audit_writer') THEN
                CREATE ROLE carebridge_audit_writer NOLOGIN;
            END IF;
        EXCEPTION
            WHEN duplicate_object OR unique_violation THEN NULL;
        END
        $$;
        """;

    /// <summary>Read and insert, nothing else; nothing for PUBLIC.</summary>
    internal const string GrantAppendOnly =
        """
        REVOKE ALL ON TABLE audit_records FROM PUBLIC;
        REVOKE ALL ON TABLE audit_records FROM carebridge_audit_writer;
        GRANT USAGE ON SCHEMA public TO carebridge_audit_writer;
        GRANT SELECT, INSERT ON TABLE audit_records TO carebridge_audit_writer;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(CreateWriterRole);
        migrationBuilder.Sql(GrantAppendOnly);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The role stays: other databases of the server may use it.
        migrationBuilder.Sql("REVOKE ALL ON TABLE audit_records FROM carebridge_audit_writer;");
    }
}
