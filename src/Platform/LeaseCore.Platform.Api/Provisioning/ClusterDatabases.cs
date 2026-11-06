using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Secrets;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Api.Clusters;
using Npgsql;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>
/// The database clusters of the companies (docs/platform.md): the platform creates a company's database with the
/// cluster's administrative connection (<see cref="ClusterConnections"/>: the registry's or
/// <c>ConnectionStrings:cluster-&lt;cluster&gt;</c>); <see cref="TenantRoles"/> hands it to the company's own role.
/// </summary>
public sealed partial class ClusterDatabases(IConfiguration configuration, ClusterConnections connections)
{
    public async Task CreateAsync(string cluster, string database, CancellationToken ct)
    {
        if (!DatabaseName().IsMatch(database))
        {
            throw new InvalidOperationException($"'{database}' is not a database name of a company.");
        }

        await using var connection = new NpgsqlConnection(ConnectionString(cluster));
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

    /// <summary>The cluster is configured: the platform has its connection string.</summary>
    public bool IsConfigured(string cluster) => connections.Find(cluster) is not null;

    /// <summary>The administrative connection to the cluster, to <paramref name="database"/> or to its default one.</summary>
    public string ConnectionString(string cluster, string? database = null)
    {
        var connectionString = connections.Find(cluster)
            ?? throw new InvalidOperationException($"The cluster {cluster} is not configured: enter its connection string in the registry or set '{TenantCatalog.ClusterConnectionName(cluster)}'.");
        return database is null ? connectionString : new NpgsqlConnectionStringBuilder(connectionString) { Database = database }.ConnectionString;
    }

    /// <summary>
    /// How another cluster's server reaches this one's <paramref name="database"/> for the logical replication of a move:
    /// <c>ConnectionStrings:cluster-&lt;cluster&gt;-replication</c> when the servers see each other by other names than the
    /// platform does, otherwise the administrative connection. In libpq's form, the one <c>CREATE SUBSCRIPTION</c> takes.
    /// </summary>
    public string ReplicationConnection(string cluster, string database)
    {
        var configured = configuration.GetConnectionString($"{TenantCatalog.ClusterConnectionName(cluster)}-replication");
        var builder = new NpgsqlConnectionStringBuilder(configured ?? ConnectionString(cluster)) { Database = database };
        return string.Join(' ', new[]
        {
            ("host", builder.Host), ("port", builder.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("dbname", builder.Database), ("user", builder.Username), ("password", builder.Password),
        }.Where(p => !string.IsNullOrEmpty(p.Item2)).Select(p => $"{p.Item1}='{p.Item2!.Replace("\\", "\\\\").Replace("'", "\\'")}'"));
    }

    /// <summary>Drops a database the platform created for a move that was cancelled; the database must be the company's name.</summary>
    public async Task DropAsync(string cluster, string database, CancellationToken ct)
    {
        if (!DatabaseName().IsMatch(database))
        {
            throw new InvalidOperationException($"'{database}' is not a database name of a company.");
        }

        await using var connection = new NpgsqlConnection(ConnectionString(cluster));
        await connection.OpenAsync(ct);
        string? owner;
        await using (var find = new NpgsqlCommand("select pg_get_userbyid(datdba) from pg_database where datname = @name", connection))
        {
            find.Parameters.AddWithValue("name", database);
            owner = await find.ExecuteScalarAsync(ct) as string;
        }

        await using (var drop = new NpgsqlCommand($"drop database if exists \"{database}\" with (force)", connection))
        {
            await drop.ExecuteNonQueryAsync(ct);
        }

        // The company's own role goes with its last database on the cluster (TenantRoles).
        if (owner is not null && owner.StartsWith(TenantSecrets.RolePrefix, StringComparison.Ordinal))
        {
            await using var statement = new NpgsqlCommand(
                """
                select format('drop role if exists %I', @owner::text)
                where not exists (select 1 from pg_database d join pg_roles r on r.oid = d.datdba where r.rolname = @owner)
                """, connection);
            statement.Parameters.AddWithValue("owner", owner);
            if (await statement.ExecuteScalarAsync(ct) is string dropRole)
            {
                await using var drop = new NpgsqlCommand(dropRole, connection);
                await drop.ExecuteNonQueryAsync(ct);
            }
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex DatabaseName();
}
