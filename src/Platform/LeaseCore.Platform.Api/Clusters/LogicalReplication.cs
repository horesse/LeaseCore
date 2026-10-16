using System.Text.RegularExpressions;
using LeaseCore.Platform.Api.Provisioning;
using Npgsql;
using NpgsqlTypes;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>How far the copy of a move is: the tables the subscription has copied and is following.</summary>
/// <param name="Ready">Tables copied and following the source.</param>
/// <param name="Total">Tables of the publication.</param>
/// <param name="Errors">Failures the subscription met while copying or applying; any of them stops the move.</param>
public sealed record ReplicationProgress(int Ready, int Total, long Errors)
{
    public bool Copied => Total > 0 && Ready == Total && Errors == 0;
}

/// <summary>
/// The SQL of a move between clusters (docs/operations.md, «Перенос между кластерами»): PostgreSQL's logical replication
/// from the company's database on the source cluster to its empty copy on the target. Every step can run again. The
/// names (databases, schemas, the publication) are the platform's own and checked, never input.
/// </summary>
public sealed partial class LogicalReplication(ClusterDatabases clusters)
{
    /// <summary>The publication, the subscription and the slot of a database's move share this name.</summary>
    public static string NameOf(string database) => $"lc_move_{database}";

    /// <summary>The source must write the logical WAL: <c>wal_level = logical</c> (CloudNativePG sets it, a plain server needs it in its settings).</summary>
    public async Task<string> WalLevelAsync(string cluster, CancellationToken ct)
    {
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster), ct);
        return (string)(await Scalar(connection, "show wal_level", ct))!;
    }

    /// <summary>
    /// Publishes the company's tables: those LeaseCore created on the target. Whatever else the source's database holds
    /// stays behind, or the subscription would fail on tables the target does not have: another service's schemas (the
    /// CritterWatch console's in the local demo database) and tables an older release left in a module's schema (the
    /// per-module Wolverine envelopes before the service tables moved to <c>system</c>). A table without a primary key
    /// (Hindsight's history) is published with its whole row as the replica identity, or its updates and deletes would
    /// fail on the source.
    /// </summary>
    public async Task PublishAsync(string cluster, string target, string database, CancellationToken ct)
    {
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster, database), ct);
        var tables = await CompanyTablesAsync(connection, target, database, ct);
        if (tables.Count == 0)
        {
            throw new InvalidOperationException($"В базе {database} нет таблиц: переносить нечего.");
        }

        await using (var keyless = new NpgsqlCommand(
            """
            select format('%I.%I', n.nspname, c.relname)
            from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where c.relkind = 'r' and format('%I.%I', n.nspname, c.relname) = any(@tables) and c.relreplident = 'd'
              and not exists (select 1 from pg_index i where i.indrelid = c.oid and i.indisprimary)
            """, connection))
        {
            keyless.Parameters.Add(new NpgsqlParameter("tables", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = tables.ToArray() });
            foreach (var table in await ReadAsync(keyless, ct))
            {
                await Execute(connection, $"alter table {table} replica identity full", ct);
            }
        }

        var name = NameOf(Checked(database));
        if (await Scalar(connection, $"select 1 from pg_publication where pubname = '{name}'", ct) is null)
        {
            await Execute(connection, $"create publication {name} for table {string.Join(", ", tables)}", ct);
        }
    }

    /// <summary>
    /// Subscribes the target to the source's publication. The target has the schema LeaseCore created and the rows of its
    /// own creation (the migrations' history): they are emptied first, the copy brings them as the source has them.
    /// </summary>
    public async Task SubscribeAsync(string source, string target, string database, CancellationToken ct)
    {
        var name = NameOf(Checked(database));
        await using var connection = await OpenAsync(clusters.ConnectionString(target, database), ct);
        if (await Scalar(connection, $"select 1 from pg_subscription where subname = '{name}'", ct) is not null)
        {
            return;
        }

        var tables = await TablesAsync(connection, await SchemasAsync(connection, ct), ct);
        if (tables.Count > 0)
        {
            await Execute(connection, $"truncate table {string.Join(", ", tables)}", ct);
        }

        var publisher = clusters.ReplicationConnection(source, database).Replace("'", "''", StringComparison.Ordinal);
        await Execute(connection, $"create subscription {name} connection '{publisher}' publication {name} with (copy_data = true, slot_name = '{name}')", ct);
    }

    /// <summary>How many tables are copied and following, and the subscription's errors.</summary>
    public async Task<ReplicationProgress> ProgressAsync(string target, string database, CancellationToken ct)
    {
        var name = NameOf(Checked(database));
        await using var connection = await OpenAsync(clusters.ConnectionString(target, database), ct);
        await using var command = new NpgsqlCommand(
            $"""
            select count(*) filter (where r.srsubstate = 'r')::int, count(*)::int,
                   coalesce((select st.apply_error_count + st.sync_error_count from pg_stat_subscription_stats st where st.subname = '{name}'), 0)
            from pg_subscription s left join pg_subscription_rel r on r.srsubid = s.oid
            where s.subname = '{name}'
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new ReplicationProgress(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2)) : new ReplicationProgress(0, 0, 0);
    }

    /// <summary>
    /// The source stops taking writes: new sessions of the database are read-only and the open ones are closed (the
    /// replication's own are not sessions of the database). Returns the WAL position every change is before.
    /// </summary>
    public async Task<string> FreezeAsync(string cluster, string database, CancellationToken ct)
    {
        Checked(database);
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster), ct);
        await Execute(connection, $"alter database {Quote(database)} set default_transaction_read_only = on", ct);
        await using (var terminate = new NpgsqlCommand(
            "select count(pg_terminate_backend(pid)) from pg_stat_activity where datname = @db and pid <> pg_backend_pid() and backend_type = 'client backend'",
            connection))
        {
            terminate.Parameters.AddWithValue("db", database);
            await terminate.ExecuteScalarAsync(ct);
        }

        return (string)(await Scalar(connection, "select pg_current_wal_lsn()::text", ct))!;
    }

    /// <summary>The source takes writes again: a move cancelled after the freeze.</summary>
    public async Task UnfreezeAsync(string cluster, string database, CancellationToken ct)
    {
        Checked(database);
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster), ct);
        await Execute(connection, $"alter database {Quote(database)} reset default_transaction_read_only", ct);
    }

    /// <summary>The target has applied everything the source wrote before <paramref name="lsn"/>.</summary>
    public async Task<bool> CaughtUpAsync(string source, string database, string lsn, CancellationToken ct)
    {
        var name = NameOf(Checked(database));
        await using var connection = await OpenAsync(clusters.ConnectionString(source), ct);
        await using var command = new NpgsqlCommand(
            "select confirmed_flush_lsn >= @lsn::pg_lsn from pg_replication_slots where slot_name = @slot", connection);
        command.Parameters.AddWithValue("lsn", lsn);
        command.Parameters.AddWithValue("slot", name);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>
    /// The replication copies rows, not the sequences: the target's take the source's last values, so the next id there is
    /// the one the source would have given.
    /// </summary>
    public async Task<int> CopySequencesAsync(string source, string target, string database, CancellationToken ct)
    {
        List<(string Name, long? Value)> sequences = [];
        await using (var from = await OpenAsync(clusters.ConnectionString(source, database), ct))
        {
            var there = await SequencesAsync(target, database, ct);
            await using var command = new NpgsqlCommand(
                "select format('%I.%I', schemaname, sequencename), last_value from pg_sequences where format('%I.%I', schemaname, sequencename) = any(@sequences)", from);
            command.Parameters.Add(new NpgsqlParameter("sequences", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = there.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                sequences.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1)));
            }
        }

        await using var to = await OpenAsync(clusters.ConnectionString(target, database), ct);
        foreach (var (name, value) in sequences.Where(s => s.Value is not null))
        {
            await using var setval = new NpgsqlCommand("select setval(@name::regclass, @value, true)", to);
            setval.Parameters.AddWithValue("name", name);
            setval.Parameters.AddWithValue("value", value!.Value);
            await setval.ExecuteScalarAsync(ct);
        }

        return sequences.Count;
    }

    /// <summary>The replication ends: the subscription with its slot on the source, then the publication.</summary>
    public async Task DropAsync(string source, string target, string database, CancellationToken ct)
    {
        var name = NameOf(Checked(database));
        await using (var to = await OpenAsync(clusters.ConnectionString(target, database), ct))
        {
            if (await Scalar(to, $"select 1 from pg_subscription where subname = '{name}'", ct) is not null)
            {
                await Execute(to, $"alter subscription {name} disable", ct);
                await Execute(to, $"drop subscription {name}", ct);
            }
        }

        await using var from = await OpenAsync(clusters.ConnectionString(source, database), ct);
        await Execute(from, $"drop publication if exists {name}", ct);
        if (await Scalar(from, $"select 1 from pg_replication_slots where slot_name = '{name}'", ct) is not null)
        {
            await Execute(from, $"select pg_drop_replication_slot('{name}')", ct);
        }
    }

    /// <summary>The source's tables that the target has too: the company's, as LeaseCore created them there.</summary>
    private async Task<List<string>> CompanyTablesAsync(NpgsqlConnection source, string target, string database, CancellationToken ct)
    {
        var tables = await TablesAsync(source, await SchemasAsync(source, ct), ct);
        await using var to = await OpenAsync(clusters.ConnectionString(target, database), ct);
        var there = await TablesAsync(to, await SchemasAsync(to, ct), ct);
        return [.. tables.Intersect(there, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>The target's sequences: the source's others belong to tables that stay behind.</summary>
    private async Task<List<string>> SequencesAsync(string target, string database, CancellationToken ct)
    {
        await using var to = await OpenAsync(clusters.ConnectionString(target, database), ct);
        await using var command = new NpgsqlCommand(
            "select format('%I.%I', schemaname, sequencename) from pg_sequences where schemaname not in ('pg_catalog', 'information_schema')", to);
        return await ReadAsync(command, ct);
    }

    private static async Task<List<string>> SchemasAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            select distinct n.nspname from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p') and n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg\_%'
            order by 1
            """, connection);
        return await ReadAsync(command, ct);
    }

    private static async Task<List<string>> TablesAsync(NpgsqlConnection connection, List<string> schemas, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "select format('%I.%I', n.nspname, c.relname) from pg_class c join pg_namespace n on n.oid = c.relnamespace where c.relkind = 'r' and n.nspname = any(@schemas)",
            connection);
        command.Parameters.Add(new NpgsqlParameter("schemas", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = schemas.ToArray() });
        return await ReadAsync(command, ct);
    }

    private static async Task<List<string>> ReadAsync(NpgsqlCommand command, CancellationToken ct)
    {
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken ct)
    {
        // The platform's own sessions run while the source is frozen: they must be able to write the catalog of the server.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Options = "-c default_transaction_read_only=off", Pooling = false };
        var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task<object?> Scalar(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(ct);
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string Checked(string database) =>
        DatabaseName().IsMatch(database) ? database : throw new InvalidOperationException($"'{database}' is not a database name of a company.");

    [GeneratedRegex("^[a-z][a-z0-9_]{1,50}$")]
    private static partial Regex DatabaseName();
}
