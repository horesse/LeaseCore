using System.Collections.Concurrent;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Npgsql;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>
/// The administrative connection string of a cluster (docs/operations.md, «Реестр кластеров»): the one entered in the
/// registry, opened with <c>Clusters:Key</c>, otherwise <c>ConnectionStrings:cluster-&lt;code&gt;</c> of the configuration.
/// The registry's is read from the catalog and kept for a short while; the endpoint that changes it forgets it at once.
/// </summary>
public sealed class ClusterConnections(IConfiguration configuration, TimeProvider clock)
{
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, (string? Connection, DateTimeOffset At)> _registry = new(StringComparer.Ordinal);

    /// <summary>The key the registry's connections are sealed with, or <see langword="null"/> when the deployment has none.</summary>
    public byte[]? Key => ClusterSecrets.KeyOf(configuration[ClusterSecrets.KeySetting]);

    /// <summary>The connection string, or <see langword="null"/> when neither the registry nor the configuration has one.</summary>
    public string? Find(string cluster) =>
        Registered(cluster) ?? (configuration.GetConnectionString(TenantCatalog.ClusterConnectionName(cluster)) is { Length: > 0 } configured ? configured : null);

    /// <summary>The address of the cluster's pool of connections in the configuration (<c>ConnectionStrings:cluster-&lt;code&gt;-pooler</c>).</summary>
    public string? ConfiguredPooler(string cluster) =>
        TenantCatalog.PoolerAddress(configuration.GetConnectionString(TenantCatalog.PoolerConnectionName(cluster))) is { } address
            ? $"{address.Host}:{address.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>
    /// Where the configuration puts the files and the search of the cluster's companies (<c>ConnectionStrings:cluster-&lt;code&gt;-storage</c>
    /// and <c>-search</c>), without keys; <see langword="null"/>: the deployment's shared ones.
    /// </summary>
    public (string? Storage, string? Search) ConfiguredSites(string cluster) => (
        configuration.GetConnectionString(DataSites.StorageConnectionName(cluster)) is { Length: > 0 } storage ? Safe(() => StorageSite.Parse(storage).Display) : null,
        configuration.GetConnectionString(DataSites.SearchConnectionName(cluster)) is { Length: > 0 } search ? Safe(() => DataSites.SearchDisplay(search)) : null);

    private static string Safe(Func<string> display)
    {
        try
        {
            return display();
        }
        catch (FormatException)
        {
            return "строка не разбирается";
        }
    }

    /// <summary>The cluster's connection is the one entered in the registry.</summary>
    public bool IsRegistered(string cluster) => Registered(cluster) is not null;

    /// <summary>
    /// The registry's connection of the cluster changed (<see langword="null"/>: back to the configuration's) or the
    /// cluster is gone: the request that changed it uses it at once, before its transaction commits.
    /// </summary>
    public void Remember(string cluster, string? connection) => _registry[cluster] = (connection, clock.GetUtcNow());

    private string? Registered(string cluster)
    {
        var now = clock.GetUtcNow();
        if (_registry.TryGetValue(cluster, out var kept) && now - kept.At < Keep)
        {
            return kept.Connection;
        }

        var connection = Read(cluster);
        _registry[cluster] = (connection, now);
        return connection;
    }

    private string? Read(string cluster)
    {
        if (configuration.GetConnectionString(PlatformConnection.Name) is not { Length: > 0 } platform)
        {
            return null;
        }

        string? sealedConnection;
        try
        {
            using var connection = new NpgsqlConnection(platform);
            connection.Open();
            using var command = new NpgsqlCommand($"select sealed_connection from {PlatformDbContext.Schema}.clusters where id = @id", connection);
            command.Parameters.AddWithValue("id", cluster);
            sealedConnection = command.ExecuteScalar() as string;
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
        {
            // The catalog is not migrated yet: the start seeds it with the configuration's clusters.
            return null;
        }

        if (sealedConnection is null)
        {
            return null;
        }

        var key = Key ?? throw new InvalidOperationException($"У кластера {cluster} строка подключения в реестре, а {ClusterSecrets.KeySetting} не задан.");
        return ClusterSecrets.Open(sealedConnection, key);
    }
}

/// <summary>A connection string entered in the registry: it must open, then it is sealed and shown without its password.</summary>
public static class EnteredConnection
{
    /// <summary>The sealed text and where it goes; a string that does not parse or connect, or a missing key, is refused.</summary>
    public static async Task<(string Sealed, string Display, string Connection)> SealAsync(ClusterConnections connections, string connectionString, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connections);
        var key = connections.Key
            ?? throw new LeaseCore.SharedKernel.Errors.DomainException($"У платформы не задан ключ {ClusterSecrets.KeySetting}: строку подключения негде хранить, задайте её в конфигурации.");
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString.Trim());
        }
        catch (ArgumentException e)
        {
            throw new LeaseCore.SharedKernel.Errors.DomainException($"Строка подключения не разбирается: {e.Message}");
        }

        if (string.IsNullOrWhiteSpace(builder.Host))
        {
            throw new LeaseCore.SharedKernel.Errors.DomainException("В строке подключения нет Host.");
        }

        try
        {
            var probe = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Timeout = 5, Pooling = false };
            await using var connection = new NpgsqlConnection(probe.ConnectionString);
            await connection.OpenAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            throw new LeaseCore.SharedKernel.Errors.DomainException($"Кластер не ответил по этой строке: {e.Message}");
        }

        return (ClusterSecrets.Seal(builder.ConnectionString, key), $"{builder.Username}@{builder.Host}:{builder.Port}", builder.ConnectionString);
    }
}
