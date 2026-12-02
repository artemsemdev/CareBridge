using Azure.Core;
using Microsoft.Azure.PostgreSQL.Auth;
using Npgsql;

namespace CareBridge.BuildingBlocks.Data.Entra;

/// <summary>
/// How a CareBridge host signs in to PostgreSQL (#60). The connection string decides, so the same code runs in both
/// places:
/// <list type="bullet">
/// <item><description>
/// <b>Password</b> (local, tests): the connection string of the Aspire PostgreSQL container carries the generated
/// password. Nothing changes; no Azure library is called.
/// </description></item>
/// <item><description>
/// <b>Microsoft Entra ID</b> (Azure): the connection string that Aspire publishes for the Flexible Server is
/// <c>Host=...;Database=...</c>, without a user name or password, and the server accepts Entra authentication only.
/// The data source signs in with the app's managed identity: the user name is the identity's name, read from its
/// token (<c>xms_mirid</c>), and every new physical connection gets a fresh access token for
/// <see cref="EntraScope"/> as its password. The credential caches the token until shortly before it expires, so
/// pooled connections never see an expired one.
/// </description></item>
/// </list>
/// </summary>
public static class CareBridgeNpgsqlAuthentication
{
    /// <summary>The token scope of Azure Database for PostgreSQL.</summary>
    public const string EntraScope = "https://ossrdbms-aad.database.windows.net/.default";

    /// <summary>
    /// Gets a value indicating whether a connection string signs in with Microsoft Entra ID: it has no password.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns><see langword="true"/> when the connection string has no password.</returns>
    public static bool UsesEntraAuthentication(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return string.IsNullOrEmpty(new NpgsqlConnectionStringBuilder(connectionString).Password);
    }

    /// <summary>
    /// Configures the data source for the authentication its connection string implies: nothing when it has a
    /// password, Microsoft Entra ID with the credential otherwise. The credential is only requested in the second case.
    /// </summary>
    /// <param name="dataSourceBuilder">The data source builder.</param>
    /// <param name="credential">Returns the host's credential (<see cref="CareBridgeAzureCredential"/>).</param>
    /// <returns>The same builder.</returns>
    public static NpgsqlDataSourceBuilder UseCareBridgeAuthentication(this NpgsqlDataSourceBuilder dataSourceBuilder, Func<TokenCredential> credential)
    {
        ArgumentNullException.ThrowIfNull(dataSourceBuilder);
        ArgumentNullException.ThrowIfNull(credential);

        if (!string.IsNullOrEmpty(dataSourceBuilder.ConnectionStringBuilder.Password))
        {
            return dataSourceBuilder;
        }

        // A token must never travel in clear text. Azure Database for PostgreSQL enforces TLS anyway; Require also rules out
        // a downgrade to plain text, which Npgsql's default (Prefer) would accept. Only an explicit Disable is kept, for a
        // test server without TLS.
        if (dataSourceBuilder.ConnectionStringBuilder.SslMode is SslMode.Allow or SslMode.Prefer)
        {
            dataSourceBuilder.ConnectionStringBuilder.SslMode = SslMode.Require;
        }

        return dataSourceBuilder.UseEntraAuthentication(credential());
    }

    /// <summary>
    /// Builds a data source for <paramref name="connectionString"/> with <see cref="UseCareBridgeAuthentication"/>.
    /// The caller owns and disposes it.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <param name="credential">Returns the host's credential.</param>
    /// <returns>The data source.</returns>
    public static NpgsqlDataSource CreateDataSource(string connectionString, Func<TokenCredential> credential)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return new NpgsqlDataSourceBuilder(connectionString)
            .UseCareBridgeAuthentication(credential)
            .Build();
    }
}
