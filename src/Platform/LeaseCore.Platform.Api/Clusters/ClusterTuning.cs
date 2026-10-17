using System.Text.Json.Nodes;
using k8s;
using k8s.Models;
using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.SharedKernel.Errors;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>A company's database the cluster holds, for the statistics.</summary>
public sealed record TenantDatabase(string Database, string TenantId, string TenantName);

/// <summary>The settings of the tab and what the cluster's statistics show (C2, «Параметры»).</summary>
/// <param name="Writer">How a new value reaches the server: <c>CloudNativePG</c> (the cluster's spec) or <c>ALTER SYSTEM</c>.</param>
/// <param name="StatsSince">Since when the server counts its statistics.</param>
public sealed record ClusterTuningState(
    string Writer, IReadOnlyList<PgSetting> Settings, ClusterSnapshot Snapshot, IReadOnlyList<Advice> Advice, DateTimeOffset? StatsSince);

/// <summary>Where a cluster's PostgreSQL settings live when an operator runs it.</summary>
public interface IOperatorSettings
{
    /// <summary>The cluster is an operator's: its settings go into its spec, <c>ALTER SYSTEM</c> is off there.</summary>
    bool Manages(string cluster);

    /// <summary>Sets <paramref name="setting"/> in the spec, or takes it out with <see langword="null"/>; the operator reloads or restarts.</summary>
    Task SetAsync(string cluster, string setting, string? value, CancellationToken ct);
}

/// <summary>Without Kubernetes every cluster is a server of its own.</summary>
public sealed class NoOperatorSettings : IOperatorSettings
{
    public bool Manages(string cluster) => false;

    public Task SetAsync(string cluster, string setting, string? value, CancellationToken ct) =>
        throw new InvalidOperationException("No operator runs the clusters here.");
}

/// <summary>
/// CloudNativePG keeps the settings in <c>spec.postgresql.parameters</c> of its <c>Cluster</c> and applies them itself: a
/// reload, or a rolling restart of the instances for those that need one. The platform patches the spec (its Role may).
/// </summary>
public sealed class CloudNativePgSettings(IKubernetes kubernetes, IOptions<BackupOptions> options) : IOperatorSettings
{
    private readonly BackupOptions _options = options.Value;

    public bool Manages(string cluster) => _options.Clusters.TryGetValue(cluster, out var c) && c.Name.Length > 0;

    public async Task SetAsync(string cluster, string setting, string? value, CancellationToken ct)
    {
        var name = _options.Clusters[cluster].Name;
        var patch = new JsonObject
        {
            ["spec"] = new JsonObject { ["postgresql"] = new JsonObject { ["parameters"] = new JsonObject { [setting] = value } } },
        };
        await kubernetes.CustomObjects.PatchNamespacedCustomObjectAsync(
            new V1Patch(patch.ToJsonString(), V1Patch.PatchType.MergePatch), RecoveryManifests.Group, RecoveryManifests.Version,
            _options.Namespace is { Length: > 0 } ns ? ns : "default", "clusters", name, cancellationToken: ct);
    }
}

/// <summary>
/// Reads a cluster's settings and statistics for the «Параметры» tab and sets a setting (docs/operations.md): through the
/// operator when one runs the cluster, else with <c>ALTER SYSTEM</c> and a reload. The settings are only those of
/// <see cref="ClusterSettings.Allowed"/>; the value is checked against the server's own limits first.
/// </summary>
public sealed class ClusterTuning(ClusterDatabases clusters, IOperatorSettings operators)
{
    public string Writer(string cluster) => operators.Manages(cluster) ? "CloudNativePG" : "ALTER SYSTEM";

    public async Task<ClusterTuningState> ReadAsync(
        string cluster, bool shared, int? diskGb, IReadOnlyList<TenantDatabase> tenants, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster), ct);
        var settings = await SettingsAsync(connection, ct);
        await using var command = new NpgsqlCommand(
            """
            select (select count(*) from pg_stat_activity where backend_type = 'client backend')::int,
                   current_setting('max_connections')::int,
                   coalesce(sum(blks_hit), 0)::bigint, coalesce(sum(blks_read), 0)::bigint,
                   coalesce(sum(temp_files), 0)::bigint, coalesce(sum(temp_bytes), 0)::bigint, min(stats_reset)
            from pg_stat_database where datname is not null;
            select d.datname, pg_database_size(d.datname), (select count(*) from pg_stat_activity a where a.datname = d.datname)::int,
                   coalesce(s.xact_commit, 0)
            from pg_database d left join pg_stat_database s on s.datid = d.oid
            where d.datname = any(@databases);
            select exists (select 1 from pg_extension where extname = 'pg_stat_statements');
            """, connection);
        command.Parameters.Add(new NpgsqlParameter("databases", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = tenants.Select(t => t.Database).ToArray() });
        int sessions, max;
        long hit, read, tempFiles, tempBytes;
        DateTimeOffset? since;
        var loads = new List<(string Database, long Size, int Connections, long Commits)>();
        bool statements;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            (sessions, max, hit, read, tempFiles, tempBytes) =
                (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5));
            since = reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6);
            await reader.NextResultAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                loads.Add((reader.GetString(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3)));
            }

            await reader.NextResultAsync(ct);
            await reader.ReadAsync(ct);
            statements = reader.GetBoolean(0);
        }

        var names = tenants.ToDictionary(t => t.Database);
        var databases = new List<DatabaseLoad>();
        foreach (var load in loads)
        {
            var (dead, live) = await RowsAsync(cluster, load.Database, ct);
            var tenant = names.GetValueOrDefault(load.Database);
            databases.Add(new DatabaseLoad(load.Database, tenant?.TenantId, tenant?.TenantName, load.Size, load.Connections, load.Commits, dead, live));
        }

        var snapshot = new ClusterSnapshot(
            shared, diskGb, sessions, max, hit, read, tempFiles, tempBytes, settings.ToDictionary(s => s.Name),
            [.. databases.OrderByDescending(d => d.SizeBytes)], statements ? await StatementsAsync(connection, ct) : null);
        return new ClusterTuningState(Writer(cluster), settings, snapshot, ClusterAdvice.Of(snapshot), since);
    }

    /// <summary>
    /// Sets <paramref name="setting"/> to <paramref name="value"/>, or back to the server's default with <see langword="null"/>.
    /// Returns the setting as the server reports it after: a setting that needs a restart waits for one.
    /// </summary>
    public async Task<PgSetting> SetAsync(string cluster, string setting, string? value, CancellationToken ct)
    {
        await using var connection = await OpenAsync(clusters.ConnectionString(cluster), ct);
        var current = (await SettingsAsync(connection, ct)).SingleOrDefault(s => s.Name == setting)
            ?? throw new DomainException($"Параметр {setting} задаёт оператор или образ, из платформы его не меняют.");
        var normalized = value is null ? null : ClusterSettings.Normalize(current, value);
        if (operators.Manages(cluster))
        {
            await operators.SetAsync(cluster, setting, normalized, ct);
            return current with { PendingRestart = current.NeedsRestart && normalized != current.Value };
        }

        // The name is one of the allowed ones and the value passed the check; the literal is quoted all the same.
        var sql = normalized is null
            ? $"alter system reset {setting}"
            : $"alter system set {setting} = '{normalized.Replace("'", "''", StringComparison.Ordinal)}'";
        try
        {
            await Execute(connection, sql, ct);
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.InvalidParameterValue or PostgresErrorCodes.InsufficientPrivilege
            or PostgresErrorCodes.CantChangeRuntimeParam or PostgresErrorCodes.FeatureNotSupported)
        {
            throw new DomainException($"Сервер не принял {setting}: {e.MessageText}");
        }

        await Execute(connection, "select pg_reload_conf()", ct);
        // The reload is asynchronous: a new session sees the server's settings after it.
        await Task.Delay(300, ct);
        await using var after = await OpenAsync(clusters.ConnectionString(cluster), ct);
        return (await SettingsAsync(after, ct)).Single(s => s.Name == setting);
    }

    private static async Task<List<PgSetting>> SettingsAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            select name, setting, unit, vartype, min_val::float8, max_val::float8, coalesce(enumvals, '{}'), context, coalesce(boot_val, ''), pending_restart
            from pg_settings where name = any(@names) order by name
            """, connection);
        command.Parameters.Add(new NpgsqlParameter("names", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = ClusterSettings.Allowed.Keys.ToArray() });
        var settings = new List<PgSetting>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            settings.Add(new PgSetting(
                reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetDouble(4), reader.IsDBNull(5) ? null : reader.GetDouble(5),
                reader.GetFieldValue<string[]>(6), reader.GetString(7), reader.GetString(8), reader.GetBoolean(9)));
        }

        return settings;
    }

    /// <summary>The dead and live rows of a database's tables: the statistics of a database are read inside it.</summary>
    private async Task<(long? Dead, long? Live)> RowsAsync(string cluster, string database, CancellationToken ct)
    {
        try
        {
            await using var connection = await OpenAsync(clusters.ConnectionString(cluster, database), ct);
            await using var command = new NpgsqlCommand(
                "select coalesce(sum(n_dead_tup), 0)::bigint, coalesce(sum(n_live_tup), 0)::bigint from pg_stat_user_tables", connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            return (reader.GetInt64(0), reader.GetInt64(1));
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException)
        {
            return (null, null);
        }
    }

    private static async Task<List<StatementLoad>> StatementsAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        try
        {
            await using var command = new NpgsqlCommand(
                """
                select d.datname, s.query, s.calls, s.total_exec_time, s.mean_exec_time
                from pg_stat_statements s join pg_database d on d.oid = s.dbid
                order by s.total_exec_time desc limit 10
                """, connection);
            var statements = new List<StatementLoad>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                statements.Add(new StatementLoad(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetDouble(3), reader.GetDouble(4)));
            }

            return statements;
        }
        catch (PostgresException)
        {
            // Installed in the database and not loaded by the server: as good as absent.
            return [];
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken ct)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 5, CommandTimeout = 15, Pooling = false };
        var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
