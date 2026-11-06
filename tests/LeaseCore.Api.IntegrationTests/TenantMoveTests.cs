extern alias platform;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Search.Index;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using platform::LeaseCore.Platform.Api.Endpoints;
using ClusterTier = platform::LeaseCore.Platform.Api.Domain.ClusterTier;
using MoveStep = platform::LeaseCore.Platform.Api.Clusters.MoveStep;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The registry of the clusters and a move of a company's database between them (docs/operations.md, «Перенос между
/// кластерами»): the platform creates the database on the target, LeaseCore its schema, PostgreSQL's logical replication
/// copies the rows, and the switch freezes the source, carries the sequences over and points the catalog at the target.
/// </summary>
public sealed class TenantMoveTests(ApiFixture api)
{
    [Fact]
    public async Task The_registry_shows_both_clusters_and_their_state()
    {
        using var platform = await api.CreatePlatformClientAsync();

        var clusters = await platform.GetJson<List<ClusterRowDto>>("/api/clusters");

        var shared = Assert.Single(clusters, c => c.Id == "shared");
        var second = Assert.Single(clusters, c => c.Id == ApiFixture.SecondCluster);
        Assert.True(shared.Health.Reachable, shared.Health.Error);
        Assert.Equal("logical", shared.Health.WalLevel);
        Assert.True(shared.NextForNewTenants);
        Assert.True(second.Health.Reachable, second.Health.Error);
        Assert.False(second.AcceptsTenants);
    }

    [Fact]
    public async Task A_cluster_entered_with_its_connection_string_answers_and_an_empty_one_leaves_the_registry()
    {
        using var platform = await api.CreatePlatformClientAsync();
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        var id = $"c{Guid.NewGuid():N}"[..10];
        var connection = new NpgsqlConnectionStringBuilder(api.ClusterDatabase(ApiFixture.SecondCluster, "postgres")) { Pooling = true }.ConnectionString;

        // A server that does not answer is refused, so is an officer of finance.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PostJson("/api/clusters", new CreateClusterRequest(
            id, "Не отвечает", ClusterTier.Dedicated, null, null, 1, false, null, "Host=127.0.0.1;Port=1;Username=postgres;Password=x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostJson("/api/clusters", new CreateClusterRequest(
            id, "Второй", ClusterTier.Dedicated, null, null, 1, false, null, connection))).StatusCode);

        var created = await platform.PostJson("/api/clusters", new CreateClusterRequest(id, "Второй по строке", ClusterTier.Dedicated, null, null, 1, false, null, connection));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var row = await created.Read<ClusterRowDto>();
        Assert.True(row.Health.Reachable, row.Health.Error);
        Assert.StartsWith("postgres@", row.Connection, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", row.Connection, StringComparison.OrdinalIgnoreCase);

        // The catalog keeps only the sealed text; the next requests reach the cluster through it.
        Assert.StartsWith("v1:", (string)(await ScalarAsync(api.PlatformDatabase, $"select sealed_connection from catalog.clusters where id = '{id}'"))!, StringComparison.Ordinal);
        Assert.True((await platform.GetJson<ClusterCardDto>($"/api/clusters/{id}")).Cluster.Health.Reachable);

        // Without a connection of its own and of the configuration it does not answer.
        var cleared = await platform.PutJson($"/api/clusters/{id}/connection", new ConnectClusterRequest(null));
        cleared.EnsureSuccessStatusCode();
        Assert.False((await platform.GetJson<ClusterCardDto>($"/api/clusters/{id}")).Cluster.Health.Reachable);

        // An empty cluster leaves the registry (one with companies stays: ClusterSettingsTests).
        Assert.Equal(HttpStatusCode.NoContent, (await platform.DeleteAsync(new Uri($"/api/clusters/{id}", UriKind.Relative), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync(new Uri($"/api/clusters/{id}", UriKind.Relative), TestContext.Current.CancellationToken)).StatusCode);
        var journal = await platform.GetJson<JsonNode>("/api/journal");
        Assert.Contains("cluster.deleted", journal.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_settings_of_a_cluster_change_on_the_server_and_its_recommendations_are_shown()
    {
        using var platform = await api.CreatePlatformClientAsync();
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        const string second = ApiFixture.SecondCluster;

        var tuning = await finance.GetJson<ClusterTuningDto>($"/api/clusters/{second}/settings");
        Assert.Equal("ALTER SYSTEM", tuning.Writer);
        Assert.True(tuning.MaxConnections > 0);
        var workMem = Assert.Single(tuning.Settings, s => s.Name == "work_mem");
        Assert.Equal(("Память", "kB"), (workMem.Group, workMem.Unit));
        Assert.Contains(tuning.Settings, s => s is { Name: "max_connections", NeedsRestart: true });
        Assert.Contains(tuning.Advice, a => a.Code == "statements");

        // Only an engineer of the clusters changes them, only the settings of the tab, only within the server's limits.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PutJson($"/api/clusters/{second}/settings/work_mem", new SetClusterSettingRequest("8MB"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PutJson($"/api/clusters/{second}/settings/wal_level", new SetClusterSettingRequest("minimal"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PutJson($"/api/clusters/{second}/settings/work_mem", new SetClusterSettingRequest("1kB"))).StatusCode);

        var set = await platform.PutJson($"/api/clusters/{second}/settings/work_mem", new SetClusterSettingRequest("8MB"));
        set.EnsureSuccessStatusCode();
        var changed = await set.Read<ClusterSettingDto>();
        Assert.Equal(("8192", "8 MB", "8MB"), (changed.Value, changed.Display, changed.SetFromRegistry));
        Assert.Equal("8MB", await ScalarAsync(api.ClusterDatabase(second, "postgres"), "show work_mem"));

        var restart = await platform.PutJson($"/api/clusters/{second}/settings/max_connections", new SetClusterSettingRequest("150")).Read<ClusterSettingDto>();
        Assert.True(restart.PendingRestart);

        // Back to the server's defaults: the test's server is the next tests' too.
        (await platform.PutJson($"/api/clusters/{second}/settings/work_mem", new SetClusterSettingRequest(null))).EnsureSuccessStatusCode();
        (await platform.PutJson($"/api/clusters/{second}/settings/max_connections", new SetClusterSettingRequest(null))).EnsureSuccessStatusCode();
        Assert.Equal("4MB", await ScalarAsync(api.ClusterDatabase(second, "postgres"), "show work_mem"));
        Assert.Null((await platform.GetJson<ClusterTuningDto>($"/api/clusters/{second}/settings")).Settings.Single(s => s.Name == "work_mem").SetFromRegistry);
    }

    [Fact]
    public async Task A_company_moves_to_another_cluster_with_its_rows_and_sequences()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var id = $"m{Guid.NewGuid():N}"[..12];
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Жук", "Ольга", null, null)))).EnsureSuccessStatusCode();
        var prepared = await WaitAsync(platform, id, c => c.Status != PlatformStatus.Provisioning || c.Provisioning?.Error is not null);
        Assert.Null(prepared.Provisioning?.Error);
        Assert.Equal("shared", prepared.Cluster);

        // Another service's schema in the company's database (CritterWatch in the local demo one) stays behind.
        await ScalarAsync(api.ClusterDatabase("shared", prepared.Database), "create schema console; create table console.nodes (id int primary key); insert into console.nodes values (1)");
        // So does a table an older release left in a module's schema (the per-module Wolverine envelopes in the demo one).
        await ScalarAsync(api.ClusterDatabase("shared", prepared.Database), "create table origination.wolverine_outgoing_envelopes (id serial primary key); insert into origination.wolverine_outgoing_envelopes default values");

        // A file and the contract index at the shared places: the cluster `second` has its own, they follow the database.
        var elastic = api.Factory.Services.GetRequiredService<ElasticsearchClient>();
        await elastic.At(null).SendAsync(HttpMethod.Put, $"{id}-{ContractIndexMapping.Name}", null, TestContext.Current.CancellationToken);
        await PutFileAsync(id, "files/1", "договор");

        // A move to where it is, to an unknown cluster or by an officer of finance is refused.
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PostJson($"/api/tenants/{id}/move", new MoveTenantRequest("shared"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.PostJson($"/api/tenants/{id}/move", new MoveTenantRequest("nowhere"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostJson($"/api/tenants/{id}/move", new MoveTenantRequest(ApiFixture.SecondCluster))).StatusCode);

        var started = await platform.PostJson($"/api/tenants/{id}/move", new MoveTenantRequest(ApiFixture.SecondCluster));
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var moved = await WaitAsync(platform, id, c => c.Move is { Step: MoveStep.Done } || c.Move?.Error is not null);

        Assert.Null(moved.Move!.Error);
        Assert.Equal(MoveStep.Done, moved.Move.Step);
        Assert.Equal(ApiFixture.SecondCluster, moved.Cluster);
        Assert.Null(moved.Maintenance);

        var source = api.ClusterDatabase("shared", moved.Database);
        var target = api.ClusterDatabase(ApiFixture.SecondCluster, moved.Database);
        var rows = await RowsAsync(source);
        Assert.Contains(rows, r => r.Value > 0);
        Assert.True(rows.Remove("console.nodes"));
        Assert.True(rows.Remove("origination.wolverine_outgoing_envelopes"));
        var copied = await RowsAsync(target);
        Assert.True(
            rows.Count == copied.Count && rows.All(r => copied.TryGetValue(r.Key, out var n) && n == r.Value),
            "Tables that differ (source → target): " + string.Join(", ", rows.Keys.Union(copied.Keys)
                .Where(k => rows.GetValueOrDefault(k, -1) != copied.GetValueOrDefault(k, -1))
                .Select(k => $"{k} {rows.GetValueOrDefault(k, -1)} → {copied.GetValueOrDefault(k, -1)}")));
        var sequences = await SequencesAsync(source);
        Assert.True(sequences.Remove("origination.wolverine_outgoing_envelopes_id_seq"));
        Assert.Equal(sequences, await SequencesAsync(target));

        // The old database is kept read-only, the replication is gone from both servers.
        Assert.Equal("on", await ScalarAsync(source, "show default_transaction_read_only"));
        Assert.Equal(0L, await ScalarAsync(source, "select count(*) from pg_publication"));
        Assert.Equal(0L, await ScalarAsync(source, "select count(*) from pg_replication_slots"));
        Assert.Equal(0L, await ScalarAsync(target, "select count(*) from pg_subscription"));
        Assert.Contains(moved.Journal, j => j.Action == "tenant.move" && j.Details.Contains("работает на кластере", StringComparison.Ordinal));

        // The files and the index are at the target's places; the company reads its file from there.
        Assert.Equal(1, moved.Move.Files);
        var catalogs = api.Factory.Services.GetRequiredService<TenantCatalog>();
        await UntilAsync(() => Task.FromResult(catalogs.Find(id)?.Storage == api.SecondStorage));
        var catalog = catalogs.Find(id)!;

        // A cluster with companies keeps its places: their files would stay behind.
        var busy = await platform.PutJson($"/api/clusters/{ApiFixture.SecondCluster}/sites", new ClusterSitesRequest(null, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, busy.StatusCode);
        Assert.Equal("договор", await ReadFileAsync(id, "files/1"));
        Assert.True(await elastic.At(api.SecondSearch).ExistsAsync($"{id}-{ContractIndexMapping.Name}", TestContext.Current.CancellationToken));
        Assert.True(await BucketExistsAsync(null, catalog.Bucket), "the source keeps its files until the old database goes");

        // The old database waits for its keeping to end; an engineer of the clusters may drop it at once, only once.
        Assert.NotNull(moved.Move.KeepUntil);
        Assert.Null(moved.Move.PurgedAt);
        var purge = new Uri($"/api/tenants/{id}/moves/{moved.Move.Id}/source", UriKind.Relative);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.DeleteAsync(purge, TestContext.Current.CancellationToken)).StatusCode);
        var purged = await platform.DeleteAsync(purge, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, purged.StatusCode);
        Assert.NotNull((await purged.Read<MoveDto>()).PurgedAt);
        Assert.Equal(0L, await ScalarAsync(api.ClusterDatabase("shared", "postgres"), $"select count(*) from pg_database where datname = '{moved.Database}'"));
        Assert.Equal(1L, await ScalarAsync(api.ClusterDatabase(ApiFixture.SecondCluster, "postgres"), $"select count(*) from pg_database where datname = '{moved.Database}'"));
        Assert.Equal(HttpStatusCode.Conflict, (await platform.DeleteAsync(purge, TestContext.Current.CancellationToken)).StatusCode);

        // With the old database go the files and the index at the old places; the new ones stay.
        await UntilAsync(async () => !await BucketExistsAsync(null, catalog.Bucket) && !await elastic.At(null).ExistsAsync($"{id}-{ContractIndexMapping.Name}", TestContext.Current.CancellationToken));
        Assert.True(await BucketExistsAsync(api.SecondStorage, catalog.Bucket));
        Assert.True(await elastic.At(api.SecondSearch).ExistsAsync($"{id}-{ContractIndexMapping.Name}", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_places_of_data_change_only_on_an_empty_cluster_and_are_kept_sealed()
    {
        using var platform = await api.CreatePlatformClientAsync();
        var id = $"s{Guid.NewGuid():N}"[..10];
        var connection = new NpgsqlConnectionStringBuilder(api.ClusterDatabase(ApiFixture.SecondCluster, "postgres")) { Pooling = true }.ConnectionString;
        (await platform.PostJson("/api/clusters", new CreateClusterRequest(id, "Свой ЦОД", ClusterTier.Dedicated, null, null, 1, false, null, connection))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PutJson($"/api/clusters/{id}/sites", new ClusterSitesRequest("Endpoint=http://s3;AccessKey=a", null))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await platform.PutJson($"/api/clusters/{id}/sites", new ClusterSitesRequest(null, "es-2:9200"))).StatusCode);
        var set = await platform.PutJson($"/api/clusters/{id}/sites", new ClusterSitesRequest(api.SecondStorage, "http://elastic:secret@es-2.internal:9200"));
        set.EnsureSuccessStatusCode();
        var row = await set.Read<ClusterRowDto>();
        Assert.True(row.StorageRegistered && row.SearchRegistered);
        Assert.Equal("es-2.internal:9200", row.Search);
        Assert.DoesNotContain("AccessKey", row.Storage, StringComparison.Ordinal);
        Assert.StartsWith("v1:", (string)(await ScalarAsync(api.PlatformDatabase, $"select sealed_search from catalog.leasecore_clusters where id = '{id}'"))!, StringComparison.Ordinal);
        var registry = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:platform"] = api.PlatformDatabase,
            ["Clusters:Key"] = ApiFixture.ClustersKey,
        }).Build();
        Assert.Equal((api.SecondStorage, "http://elastic:secret@es-2.internal:9200"), DataSites.Of(registry, id));

        (await platform.PutJson($"/api/clusters/{id}/sites", new ClusterSitesRequest(null, null))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await platform.DeleteAsync(new Uri($"/api/clusters/{id}", UriKind.Relative), TestContext.Current.CancellationToken)).StatusCode);
    }

    private async Task PutFileAsync(string tenantId, string key, string text)
    {
        var tenants = api.Factory.Services.GetRequiredService<CurrentTenant>();
        using (tenants.Use(tenants.All.Single(t => t.Id == tenantId)))
        {
            using var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
            await api.Factory.Services.GetRequiredService<IFileStorage>().PutAsync(key, content, "text/plain", TestContext.Current.CancellationToken);
        }
    }

    private async Task<string> ReadFileAsync(string tenantId, string key)
    {
        var tenants = api.Factory.Services.GetRequiredService<CurrentTenant>();
        using (tenants.Use(tenants.All.Single(t => t.Id == tenantId)))
        {
            await using var stream = await api.Factory.Services.GetRequiredService<IFileStorage>().OpenAsync(key, TestContext.Current.CancellationToken);
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The bucket at the deployment's storage (<see langword="null"/>) or at a cluster's own.</summary>
    private async Task<bool> BucketExistsAsync(string? storage, string bucket)
    {
        var tenants = api.Factory.Services.GetRequiredService<CurrentTenant>();
        using (tenants.Use(new LeaseCoreTenant { Id = "probe", Identifier = "probe", Name = "probe", ConnectionString = "Host=none", Bucket = bucket, Storage = storage }))
        {
            try
            {
                await api.Factory.Services.GetRequiredService<IFileStorage>().OpenAsync("files/1", TestContext.Current.CancellationToken);
                return true;
            }
            catch (Amazon.S3.AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }
        }
    }

    /// <summary>LeaseCore learns of a move and cleans the old places on messages from the platform: a moment after the response.</summary>
    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!await done())
        {
            Assert.True(DateTime.UtcNow < deadline, "LeaseCore did not catch up with the platform within a minute");
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The preparation and the move run fresh databases through every module's migrations: longer than a request.</summary>
    private static async Task<TenantCardDto> WaitAsync(HttpClient platform, string id, Func<TenantCardDto, bool> done)
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
            if (done(card) || DateTime.UtcNow > deadline)
            {
                return card;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<Dictionary<string, long>> RowsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            """
            select format('%I.%I', n.nspname, c.relname) from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where c.relkind = 'r' and n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg\_%' order by 1
            """, connection))
        await using (var reader = await list.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var rows = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            await using var count = new NpgsqlCommand($"select count(*) from {table}", connection);
            rows[table] = (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        }

        return rows;
    }

    private static async Task<Dictionary<string, long?>> SequencesAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "select format('%I.%I', schemaname, sequencename), last_value from pg_sequences where schemaname not like 'pg\\_%' order by 1", connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var sequences = new Dictionary<string, long?>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            sequences[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetInt64(1);
        }

        return sequences;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
