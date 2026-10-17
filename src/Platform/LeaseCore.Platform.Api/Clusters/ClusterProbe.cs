using System.Diagnostics;
using LeaseCore.Platform.Api.Provisioning;
using Npgsql;
using NpgsqlTypes;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>A database of a company as its cluster reports it.</summary>
/// <param name="Database">The database's name.</param>
/// <param name="SizeBytes">Its size on disk.</param>
/// <param name="Connections">Its open sessions now.</param>
/// <param name="ReadOnly">New sessions are read-only: the source of a move after its switch.</param>
public sealed record DatabaseStats(string Database, long SizeBytes, int Connections, bool ReadOnly);

/// <summary>What a cluster answers now (C1, C2); <see cref="Error"/> when it does not.</summary>
/// <param name="Reachable">The platform connected.</param>
/// <param name="Version">PostgreSQL's version.</param>
/// <param name="WalLevel"><c>logical</c> lets a company move away from it.</param>
/// <param name="Connections">Open sessions of the server.</param>
/// <param name="MaxConnections">The server's limit of sessions.</param>
/// <param name="LatencyMs">How long the platform's connection and query took.</param>
/// <param name="Databases">The companies' databases found on it.</param>
/// <param name="Error">Why it did not answer, for the engineer.</param>
public sealed record ClusterState(
    bool Reachable, string? Version, string? WalLevel, int Connections, int MaxConnections, int LatencyMs,
    IReadOnlyList<DatabaseStats> Databases, string? Error)
{
    public long SizeBytes => Databases.Sum(d => d.SizeBytes);

    public static ClusterState Unconfigured(string cluster) =>
        new(false, null, null, 0, 0, 0, [], $"Нет строки подключения: введите её в реестре или задайте cluster-{cluster} в настройках платформы.");
}

/// <summary>Asks a cluster how it is, with the platform's administrative connection and a short timeout.</summary>
public sealed class ClusterProbe(ClusterDatabases clusters)
{
    public async Task<ClusterState> ProbeAsync(string cluster, IReadOnlyCollection<string> databases, CancellationToken ct)
    {
        if (!clusters.IsConfigured(cluster))
        {
            return ClusterState.Unconfigured(cluster);
        }

        var watch = Stopwatch.StartNew();
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(clusters.ConnectionString(cluster)) { Timeout = 3, CommandTimeout = 5 };
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand(
                """
                select current_setting('server_version'), current_setting('wal_level'),
                       (select count(*) from pg_stat_activity where backend_type = 'client backend')::int,
                       current_setting('max_connections')::int;
                select d.datname, pg_database_size(d.datname), (select count(*) from pg_stat_activity a where a.datname = d.datname)::int,
                       coalesce((select s.setconfig @> array['default_transaction_read_only=on'] from pg_db_role_setting s
                                 where s.setdatabase = d.oid and s.setrole = 0), false)
                from pg_database d where d.datname = any(@databases) order by d.datname;
                """, connection);
            command.Parameters.Add(new NpgsqlParameter("databases", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = databases.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var (version, wal, sessions, max) = (reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3));
            await reader.NextResultAsync(ct);
            var stats = new List<DatabaseStats>();
            while (await reader.ReadAsync(ct))
            {
                stats.Add(new DatabaseStats(reader.GetString(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetBoolean(3)));
            }

            return new ClusterState(true, version.Split(' ')[0], wal, sessions, max, (int)watch.ElapsedMilliseconds, stats, null);
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            return new ClusterState(false, null, null, 0, 0, (int)watch.ElapsedMilliseconds, [], e.Message);
        }
    }
}
