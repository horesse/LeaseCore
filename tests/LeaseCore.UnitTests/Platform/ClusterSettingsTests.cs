using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Platform;

/// <summary>The check of a PostgreSQL setting and the recommendations of the «Параметры» tab (docs/operations.md).</summary>
public sealed class ClusterSettingsTests
{
    private static readonly PgSetting WorkMem = new("work_mem", "4096", "kB", "integer", 64, 2147483647, [], "user", "4096", false);
    private static readonly PgSetting SharedBuffers = new("shared_buffers", "16384", "8kB", "integer", 16, 1073741823, [], "postmaster", "1024", false);
    private static readonly PgSetting MaxConnections = new("max_connections", "100", null, "integer", 1, 262143, [], "postmaster", "100", false);
    private static readonly PgSetting Factor = new("autovacuum_vacuum_scale_factor", "0.2", null, "real", 0, 100, [], "sighup", "0.2", false);
    private static readonly PgSetting Idle = new("idle_in_transaction_session_timeout", "0", "ms", "integer", 0, 2147483647, [], "user", "0", false);
    private static readonly PgSetting Timeout = new("statement_timeout", "0", "ms", "integer", 0, 2147483647, [], "user", "0", false);

    [Fact]
    public void A_value_with_a_unit_is_checked_in_the_settings_own_unit()
    {
        Assert.Equal(262144, ClusterSettings.InUnit(WorkMem, "256MB"));
        Assert.Equal("256MB", ClusterSettings.Normalize(WorkMem, " 256 MB "));
        Assert.Equal("8192", ClusterSettings.Normalize(WorkMem, "8192"));
        Assert.Equal(60_000, ClusterSettings.InUnit(Timeout, "1min"));

        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(WorkMem, "32kB"));
        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(WorkMem, "5min"));
        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(WorkMem, "много"));
        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(MaxConnections, "150.5"));
        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(MaxConnections, "100MB"));
        Assert.Equal("0.05", ClusterSettings.Normalize(Factor, "0.05"));
    }

    [Fact]
    public void A_setting_outside_the_tab_is_refused()
    {
        var wal = new PgSetting("wal_level", "logical", null, "enum", null, null, ["minimal", "replica", "logical"], "postmaster", "replica", false);
        Assert.Throws<DomainException>(() => ClusterSettings.Normalize(wal, "minimal"));
    }

    [Fact]
    public void A_value_is_shown_in_the_largest_unit_it_divides_into()
    {
        Assert.Equal("128 MB", SharedBuffers.Display);
        Assert.Equal("4 MB", WorkMem.Display);
        Assert.Equal("100", MaxConnections.Display);
        Assert.Equal("1 min", ClusterSettings.Display("60000", "ms", "integer"));
        Assert.Equal("1500 ms", ClusterSettings.Display("1500", "ms", "integer"));
        Assert.Equal("-1 kB", ClusterSettings.Display("-1", "kB", "integer"));
        Assert.Equal(128d * 1024 * 1024, ClusterSettings.Bytes(SharedBuffers));
    }

    private static ClusterSnapshot Snapshot(
        int connections = 20, long hit = 1_000_000, long read = 1_000, long tempBytes = 0, IReadOnlyList<DatabaseLoad>? databases = null,
        IReadOnlyList<StatementLoad>? statements = null, int? disk = null) => new(
        true, disk, connections, 100, hit, read, tempBytes > 0 ? 40 : 0, tempBytes,
        new[] { WorkMem, SharedBuffers, MaxConnections, Factor, Idle with { Value = "600000" } }.ToDictionary(s => s.Name),
        databases ?? [], statements ?? []);

    [Fact]
    public void A_healthy_cluster_gets_no_recommendation()
    {
        Assert.Empty(ClusterAdvice.Of(Snapshot()));
    }

    [Fact]
    public void Busy_connections_suggest_a_higher_limit_and_name_the_busiest_database()
    {
        var advice = Assert.Single(ClusterAdvice.Of(Snapshot(
            connections: 86, databases: [new DatabaseLoad("leasecore", "demo", "Демо лизинг", 1L << 30, 60, 10, 0, 100)])));

        Assert.Equal("connections", advice.Code);
        Assert.Equal(AdviceLevel.Warning, advice.Level);
        Assert.Equal(("max_connections", "150"), (advice.Setting, advice.Value));
        Assert.Contains("leasecore (60)", advice.Detail, StringComparison.Ordinal);
        Assert.Equal(AdviceLevel.Critical, ClusterAdvice.Of(Snapshot(connections: 97))[0].Level);
    }

    [Fact]
    public void Disk_reads_temp_files_and_dead_rows_suggest_the_setting_that_helps()
    {
        var advice = ClusterAdvice.Of(Snapshot(
            hit: 950_000, read: 50_000, tempBytes: 500L << 20,
            databases: [new DatabaseLoad("leasecore_neman", "neman", "Неман", 1L << 30, 1, 10, 50_000, 100_000)]));

        Assert.Equal(("shared_buffers", "256MB"), Find(advice, "cache"));
        Assert.Equal(("work_mem", "8MB"), Find(advice, "temp-files"));
        Assert.Equal(("autovacuum_vacuum_scale_factor", "0.05"), Find(advice, "dead-rows"));
    }

    [Fact]
    public void Without_statistics_of_queries_the_tab_says_how_to_get_them_and_a_slow_query_is_named()
    {
        Assert.Contains(ClusterAdvice.Of(Snapshot() with { Statements = null }), a => a.Code == "statements");
        var slow = Assert.Single(ClusterAdvice.Of(Snapshot(statements: [new StatementLoad("leasecore", "select   *\n from contracts", 12, 9000, 750)])));
        Assert.Equal("slow-query", slow.Code);
        Assert.EndsWith("select * from contracts", slow.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void The_company_that_loads_a_shared_cluster_most_is_a_candidate_to_move()
    {
        var advice = ClusterAdvice.Of(Snapshot(databases:
        [
            new DatabaseLoad("leasecore", "demo", "Демо лизинг", 8L << 30, 5, 9_000, 0, 1),
            new DatabaseLoad("leasecore_neman", "neman", "Неман", 1L << 30, 5, 1_000, 0, 1),
        ]));

        var move = Assert.Single(advice);
        Assert.Equal(("move", "demo"), (move.Code, move.TenantId));
        Assert.Null(move.Setting);
        Assert.Empty(ClusterAdvice.Of(Snapshot(databases: [new DatabaseLoad("leasecore", "demo", "Демо лизинг", 8L << 30, 5, 9_000, 0, 1)])));
    }

    [Fact]
    public void A_full_disk_is_critical()
    {
        var advice = ClusterAdvice.Of(Snapshot(disk: 10, databases: [new DatabaseLoad("leasecore", null, null, 95L << 28, 1, 1, 0, 1)]));
        Assert.Equal(AdviceLevel.Critical, Assert.Single(advice, a => a.Code == "disk").Level);
    }

    [Fact]
    public void A_sealed_connection_opens_only_with_its_key()
    {
        var key = ClusterSecrets.KeyOf("a-key-of-the-clusters-of-forty-characters")!;
        var sealedText = ClusterSecrets.Seal("Host=pg-2;Username=postgres;Password=secret", key);

        Assert.StartsWith("v1:", sealedText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", sealedText, StringComparison.Ordinal);
        Assert.NotEqual(sealedText, ClusterSecrets.Seal("Host=pg-2;Username=postgres;Password=secret", key));
        Assert.Equal("Host=pg-2;Username=postgres;Password=secret", ClusterSecrets.Open(sealedText, key));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => ClusterSecrets.Open(sealedText, ClusterSecrets.KeyOf("another-key-of-the-clusters-forty-chars!")!));
        Assert.Null(ClusterSecrets.KeyOf(null));
        Assert.Throws<InvalidOperationException>(() => ClusterSecrets.KeyOf("short"));
    }

    [Fact]
    public void A_cluster_leaves_the_registry_only_empty_and_idle()
    {
        var cluster = Cluster.Register("pg-2", "Второй", ClusterTier.Dedicated, null, null, 1, false, null, DateTimeOffset.UnixEpoch, "platform.owner");

        Assert.Throws<DomainException>(() => cluster.EnsureRemovable(1, 0, 0));
        Assert.Throws<DomainException>(() => cluster.EnsureRemovable(0, 1, 0));
        Assert.Throws<DomainException>(() => cluster.EnsureRemovable(0, 0, 1));
        cluster.EnsureRemovable(0, 0, 0);
    }

    private static (string?, string?) Find(IReadOnlyList<Advice> advice, string code)
    {
        var found = Assert.Single(advice, a => a.Code == code);
        return (found.Setting, found.Value);
    }
}
