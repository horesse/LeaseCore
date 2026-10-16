using System.Net;
using k8s;
using k8s.Autorest;
using LeaseCore.Platform.Api.Backups;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LeaseCore.Kubernetes.Tests;

/// <summary>
/// CloudNativePG's backups of the chart's PostgreSQL and the platform's restore at a moment, on a real cluster
/// (deploy/kind/backups.sh): the WAL reaches RustFS, a full copy is there, and <see cref="CloudNativePgBackups"/> raises
/// a company's database as it was at the moment beside the current one, with the platform's service account only.
/// </summary>
public sealed class PointInTimeRestoreTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(10);

    private static string Namespace => Environment.GetEnvironmentVariable("KIND_NAMESPACE") ?? "leasecore";

    /// <summary>The chart's PostgreSQL through <c>kubectl port-forward</c>.</summary>
    private static string Postgres(string database) => new NpgsqlConnectionStringBuilder
    {
        Host = "localhost",
        Port = int.Parse(Environment.GetEnvironmentVariable("KIND_POSTGRES_PORT") ?? "15432", System.Globalization.CultureInfo.InvariantCulture),
        Username = "postgres",
        Password = Environment.GetEnvironmentVariable("PGPASSWORD") ?? throw new InvalidOperationException("PGPASSWORD is not set."),
        Database = database,
        Pooling = false,
    }.ConnectionString;

    [Fact]
    public async Task A_database_comes_back_as_it_was_at_the_moment()
    {
        var ct = TestContext.Current.CancellationToken;
        var backups = Backups();

        // The chart's ScheduledBackup takes the first full copy at once; the WAL archive follows the cluster.
        var state = await UntilAsync(() => backups.StateAsync("shared", ct), s => s is { Configured: true, Archiving: true, LastBackup: not null, FirstPoint: not null }, TimeSpan.FromMinutes(10), ct);
        Assert.Equal("30d", state.Retention);
        Assert.Contains(state.Backups, b => b.Phase == "completed" && b.Scheduled);

        await ExecuteAsync(Postgres("postgres"), "drop database if exists lc_kind with (force)", ct);
        await ExecuteAsync(Postgres("postgres"), "create database lc_kind", ct);
        await ExecuteAsync(Postgres("lc_kind"), "create table deals (label text); insert into deals values ('before'), ('kept')", ct);
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        var moment = new DateTimeOffset((DateTime)(await ScalarAsync(Postgres("lc_kind"), "select now()", ct))!);
        await Task.Delay(TimeSpan.FromSeconds(3), ct);
        await ExecuteAsync(Postgres("lc_kind"), "insert into deals values ('lost')", ct);

        // The segment with the moment and the change after it goes to the archive now, not in five minutes.
        var segment = (string)(await ScalarAsync(Postgres("postgres"), "select pg_walfile_name(pg_switch_wal())", ct))!;
        await UntilAsync(
            async () => (string?)await ScalarAsync(Postgres("postgres"), "select last_archived_wal from pg_stat_archiver", ct) ?? "",
            archived => string.CompareOrdinal(archived, segment) >= 0, TimeSpan.FromMinutes(5), ct);

        var request = new RecoveryRequest("kind-1", "shared", "lc_kind", "lc_kind_restored", moment);
        var progress = await UntilAsync(() => backups.RecoverAsync(request, ct), p => p.Phase is RecoveryPhase.Ready or RecoveryPhase.Failed, TimeSpan.FromMinutes(20), ct);
        Assert.True(progress.Phase == RecoveryPhase.Ready, $"{progress.Text}: {progress.Error}");

        var rows = new List<string>();
        await using (var connection = await OpenAsync(Postgres("lc_kind_restored"), ct))
        {
            await using var command = new NpgsqlCommand("select label from deals order by label", connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(reader.GetString(0));
            }
        }

        Assert.Equal(["before", "kept"], rows);

        // What the recovery raised goes; the copy stays on the cluster.
        await backups.CleanupAsync(request, ct);
        await UntilAsync(async () => await RecoveryClusterExistsAsync(request, ct), exists => !exists, TimeSpan.FromMinutes(3), ct);
        Assert.Equal(1L, await ScalarAsync(Postgres("postgres"), "select count(*) from pg_database where datname = 'lc_kind_restored'", ct));
    }

    /// <summary>
    /// The platform as the chart runs it: CloudNativePG's backups through the API server with the token of its service
    /// account (<c>KIND_TOKEN</c>), so the chart's Role is what the test may do.
    /// </summary>
    private static CloudNativePgBackups Backups() =>
        new(Client(), Options.Create(new BackupOptions
        {
            Provider = BackupOptions.CloudNativePg,
            Namespace = Namespace,
            Clusters = { ["shared"] = new BackupCluster { Name = "postgres", ObjectStore = "postgres-backups" } },
        }), TimeProvider.System);

    private static k8s.Kubernetes Client()
    {
        var config = KubernetesClientConfiguration.BuildDefaultConfig();
        if (Environment.GetEnvironmentVariable("KIND_TOKEN") is { Length: > 0 } token)
        {
            config = new KubernetesClientConfiguration
            {
                Host = config.Host,
                SslCaCerts = config.SslCaCerts,
                SkipTlsVerify = config.SkipTlsVerify,
                AccessToken = token,
                Namespace = Namespace,
            };
        }

        return new k8s.Kubernetes(config);
    }

    private static async Task<bool> RecoveryClusterExistsAsync(RecoveryRequest request, CancellationToken ct)
    {
        using var client = new k8s.Kubernetes(KubernetesClientConfiguration.BuildDefaultConfig());
        try
        {
            await client.CustomObjects.GetNamespacedCustomObjectAsync(
                RecoveryManifests.Group, RecoveryManifests.Version, Namespace, "clusters", RecoveryManifests.ClusterName(request.Name), ct);
            return true;
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done, TimeSpan limit, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + limit;
        while (true)
        {
            var value = await read();
            TestContext.Current.SendDiagnosticMessage($"{DateTime.UtcNow:HH:mm:ss} {value}");
            if (done(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Not done in {limit}: {value}");
            }

            await Task.Delay(Poll, ct);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken ct)
    {
        await using var connection = await OpenAsync(connectionString, ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql, CancellationToken ct)
    {
        await using var connection = await OpenAsync(connectionString, ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(ct);
    }

    /// <summary>
    /// A connection through the port-forward, which the script restarts when a stream breaks: a refusal in that second
    /// is tried again.
    /// </summary>
    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var connection = new NpgsqlConnection(connectionString);
            try
            {
                await connection.OpenAsync(ct);
                return connection;
            }
            catch (NpgsqlException) when (attempt < 15)
            {
                await connection.DisposeAsync();
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}
