using System.Security.Cryptography;
using System.Text;
using Insights.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// A checksum of the projections' content: per table, the MD5 of its rows as JSON in a fixed order, without the audit
/// columns (they say when a row was written, which a rebuild changes by design); overall, the SHA-256 of the table
/// checksums. Two databases whose projections hold the same facts have the same checksum, whatever order the events
/// arrived in and however they were built.
/// </summary>
internal static class ProjectionChecksum
{
    /// <summary>Computes the checksum of the projection tables in a schema.</summary>
    /// <param name="database">The database, in a transaction (the time zone is set for it alone).</param>
    /// <param name="schema">The schema: <c>public</c> for the live tables.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The checksum, 64 hexadecimal digits, and each table's.</returns>
    public static async Task<(string Checksum, IReadOnlyDictionary<string, string> Tables)> ComputeAsync(
        DatabaseFacade database,
        string schema,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        // The JSON text of a timestamptz depends on the session's time zone.
        await database.ExecuteSqlRawAsync("SET LOCAL TimeZone = 'UTC'", cancellationToken);

        var tables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in ProjectionModel.Tables)
        {
            // Identifiers from a fixed list, never from a request.
#pragma warning disable EF1002
            var rows = await database.SqlQueryRaw<string>(
                $"""
                SELECT md5(coalesce(string_agg(row_json, E'\n' ORDER BY row_json COLLATE "C"), '')) AS "Value"
                FROM (
                    SELECT (to_jsonb(t) - 'created_at' - 'updated_at' - 'created_by' - 'updated_by')::text AS row_json
                    FROM "{schema}"."{table}" AS t
                ) AS rows
                """).ToListAsync(cancellationToken);
#pragma warning restore EF1002
            tables[table] = rows.Single();
        }

        var all = string.Join('\n', tables.Select(pair => $"{pair.Key}:{pair.Value}"));
        return (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all))), tables);
    }
}
