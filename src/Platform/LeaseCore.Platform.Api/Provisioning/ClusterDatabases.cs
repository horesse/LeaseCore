using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Tenancy;
using Npgsql;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>
/// The database clusters of the companies (docs/platform.md): the platform creates a company's database with the
/// cluster's administrative connection <c>ConnectionStrings:cluster-&lt;cluster&gt;</c>. A role per company and the
/// secrets store come with the operations of the platform (CloudNativePG, OpenBao).
/// </summary>
public sealed partial class ClusterDatabases(IConfiguration configuration)
{
    public async Task CreateAsync(string cluster, string database, CancellationToken ct)
    {
        if (!DatabaseName().IsMatch(database))
        {
            throw new InvalidOperationException($"'{database}' is not a database name of a company.");
        }

        var connectionString = configuration.GetConnectionString(TenantCatalog.ClusterConnectionName(cluster))
            ?? throw new InvalidOperationException($"The cluster {cluster} is not configured: set the connection string '{TenantCatalog.ClusterConnectionName(cluster)}'.");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("select 1 from pg_database where datname = @name", connection))
        {
            exists.Parameters.AddWithValue("name", database);
            if (await exists.ExecuteScalarAsync(ct) is not null)
            {
                return;
            }
        }

        // The name is checked above: lower-case latin letters, digits and underscores only.
        await using var create = new NpgsqlCommand($"create database \"{database}\"", connection);
        try
        {
            await create.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.DuplicateDatabase)
        {
            // Created by the same step running twice.
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex DatabaseName();
}
