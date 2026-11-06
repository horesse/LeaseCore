using System.Text.Json;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Platform.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The platform's catalog of companies (docs/platform.md): LeaseCore reads the view <c>catalog.leasecore_tenants</c> of the
/// platform's database once at start, read-only, and then follows the platform's events (<see cref="TenantChanged"/>,
/// <see cref="TenantProvisioningRequested"/>).
/// </summary>
public static class PlatformCatalog
{
    /// <summary>The jsonb columns of the view are written by the platform's EF with the web defaults (camelCase).</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The platform's database.</summary>
    public const string ConnectionName = "platform";

    /// <summary>The view LeaseCore reads; the platform's migrations own it.</summary>
    public const string View = "catalog.leasecore_tenants";

    /// <summary>
    /// How long the start waits for the platform's migrations to create the view (<c>Tenancy:PlatformWait</c>): on a fresh
    /// stand the platform and LeaseCore start together, and the view appears with the platform's first migration.
    /// </summary>
    private static readonly TimeSpan DefaultWait = TimeSpan.FromMinutes(2);

    public static bool IsConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration?.GetConnectionString(ConnectionName));

    /// <summary>
    /// The companies of the catalog, the ones being prepared among them (they answer 503 until they are ready). An empty
    /// catalog is a fresh platform: the API starts and waits for the first company.
    /// </summary>
    public static TenantCatalog Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var deadline = DateTimeOffset.UtcNow + configuration.GetValue("Tenancy:PlatformWait", DefaultWait);
        while (true)
        {
            try
            {
                return Read(configuration);
            }
            catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName or PostgresErrorCodes.UndefinedColumn
                && DateTimeOffset.UtcNow < deadline)
            {
                // The platform has not migrated its catalog yet, or not to this release's view.
                Thread.Sleep(TimeSpan.FromSeconds(2));
            }
        }
    }

    private static TenantCatalog Read(IConfiguration configuration)
    {
        var records = new List<TenantRecord>();
        using (var connection = new NpgsqlConnection(configuration.GetConnectionString(ConnectionName)))
        {
            connection.Open();
            using var command = new NpgsqlCommand(
                $"select id, name, status, reason, since, data_kept_until, features, cluster, database, bucket, demo, plan, quotas::text, unpaid_invoice::text, maintenance, role from {View} order by id",
                connection);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new TenantRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5),
                    reader.GetFieldValue<string[]>(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.GetBoolean(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : JsonSerializer.Deserialize<TenantQuota[]>(reader.GetString(12), Json),
                    reader.IsDBNull(13) ? null : JsonSerializer.Deserialize<UnpaidInvoice>(reader.GetString(13), Json),
                    reader.IsDBNull(14) ? null : reader.GetString(14),
                    reader.IsDBNull(15) ? null : reader.GetString(15)));
            }
        }

        return new TenantCatalog(
            records.Select(r => TenantCatalog.TenantOf(r, configuration)),
            records.ToDictionary(r => r.Id, TenantCatalog.StateOf, StringComparer.Ordinal),
            allowEmpty: true);
    }

    /// <summary>The view of the clusters' connections entered in the platform's registry, sealed.</summary>
    public const string ClustersView = "catalog.leasecore_clusters";

    /// <summary>
    /// The connection string of <paramref name="cluster"/> entered in the platform's registry (docs/operations.md,
    /// «Реестр кластеров»), opened with <c>Clusters:Key</c>; <see langword="null"/> without the platform or without an
    /// entered one. Read each time: a changed connection comes with the companies' <see cref="TenantChanged"/>.
    /// </summary>
    public static string? ClusterConnection(IConfiguration configuration, string cluster)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Registered(configuration, cluster) is not { SealedConnection: { } sealedConnection })
        {
            return null;
        }

        var key = ClusterSecrets.KeyOf(configuration[ClusterSecrets.KeySetting])
            ?? throw new InvalidOperationException($"The cluster {cluster} has its connection in the platform's registry: set {ClusterSecrets.KeySetting}, the platform's key.");
        return ClusterSecrets.Open(sealedConnection, key);
    }

    /// <summary>
    /// The address (<c>host:port</c>) of the pool of connections in front of <paramref name="cluster"/> entered in the
    /// platform's registry (docs/operations.md, «Пул подключений»); <see langword="null"/> without one.
    /// </summary>
    public static (string Host, int Port)? ClusterPooler(IConfiguration configuration, string cluster)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return TenantCatalog.PoolerAddress(Registered(configuration, cluster)?.Pooler);
    }

    /// <summary>
    /// The places of a company's files and search on <paramref name="cluster"/> entered in the platform's registry
    /// (docs/operations.md, «Места данных»), opened with <c>Clusters:Key</c>; a <see langword="null"/> one is not entered.
    /// </summary>
    public static (string? Storage, string? Search) ClusterSites(IConfiguration configuration, string cluster)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Registered(configuration, cluster) is not { } registered || (registered.SealedStorage, registered.SealedSearch) is (null, null))
        {
            return (null, null);
        }

        var key = ClusterSecrets.KeyOf(configuration[ClusterSecrets.KeySetting])
            ?? throw new InvalidOperationException($"The cluster {cluster} has its places of data in the platform's registry: set {ClusterSecrets.KeySetting}, the platform's key.");
        return (
            registered.SealedStorage is { } storage ? ClusterSecrets.Open(storage, key) : null,
            registered.SealedSearch is { } search ? ClusterSecrets.Open(search, key) : null);
    }

    private sealed record RegisteredCluster(string? SealedConnection, string? Pooler, string? SealedStorage, string? SealedSearch);

    private static RegisteredCluster? Registered(IConfiguration configuration, string cluster)
    {
        if (!IsConfigured(configuration))
        {
            return null;
        }

        try
        {
            using var connection = new NpgsqlConnection(configuration.GetConnectionString(ConnectionName));
            connection.Open();
            using var command = new NpgsqlCommand($"select sealed_connection, pooler, sealed_storage, sealed_search from {ClustersView} where id = @id", connection);
            command.Parameters.AddWithValue("id", cluster);
            using var reader = command.ExecuteReader();
            return reader.Read() ? new(Text(reader, 0), Text(reader, 1), Text(reader, 2), Text(reader, 3)) : null;
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName or PostgresErrorCodes.UndefinedColumn)
        {
            // A platform from before the registry's connections, pools or places of data.
            return null;
        }

        static string? Text(NpgsqlDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);
    }

    /// <summary>
    /// The topics between LeaseCore and the platform: the catalog's changes (every process reads them), the requests to
    /// prepare a company (one process prepares it) and the answers.
    /// </summary>
    public static IHostApplicationBuilder AddPlatformTopics(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .AddIncomingIntegrationTopic(PlatformTopics.Tenants, PlatformTopics.Partitions, t => t.Event<TenantChanged>(e => e.Tenant.Id), broadcast: true)
            .AddIncomingIntegrationTopic(PlatformTopics.Provisioning, PlatformTopics.Partitions, t => t
                .Event<TenantProvisioningRequested>(e => e.Tenant.Id)
                .Event<TenantMoveSchemaRequested>(e => e.Tenant.Id)
                .Event<TenantRestoreSchemaRequested>(e => e.Tenant.Id)
                .Event<TenantDeletionRequested>(e => e.Tenant.Id)
                .Event<TenantMoveDataRequested>(e => e.Tenant.Id)
                .Event<TenantSiteCleanupRequested>(e => e.TenantId))
            .AddOutgoingIntegrationTopic(PlatformTopics.Tenancy, PlatformTopics.Partitions, t => t
                .Event<TenantPrepared>(e => e.TenantId)
                .Event<TenantPreparationFailed>(e => e.TenantId)
                .Event<TenantMoveSchemaPrepared>(e => e.TenantId)
                .Event<TenantMoveSchemaFailed>(e => e.TenantId)
                .Event<TenantRestoreSchemaPrepared>(e => e.TenantId)
                .Event<TenantRestoreSchemaFailed>(e => e.TenantId)
                .Event<TenantDataDeleted>(e => e.TenantId)
                .Event<TenantDataDeletionFailed>(e => e.TenantId)
                .Event<TenantMoveDataCopied>(e => e.TenantId)
                .Event<TenantMoveDataFailed>(e => e.TenantId)
                .Event<TenantUsageReported>(e => e.TenantId));
    }
}
