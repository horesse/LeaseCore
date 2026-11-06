using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Secrets;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The tenants this API serves and their state (docs/multitenancy.md). Read at start from the platform's catalog when
/// <c>ConnectionStrings:platform</c> is set (the view <c>catalog.leasecore_tenants</c>, see <see cref="PlatformCatalog"/>),
/// otherwise from the configuration: <c>Tenancy:Tenants:N:Id</c> and <c>:Name</c> (and <c>:Bucket</c> to keep an existing
/// bucket), with the database in the connection string <c>tenant-&lt;id&gt;</c>, and the company's status and plan in
/// <c>:Status</c>, <c>:Reason</c>, <c>:Since</c>, <c>:DataKeptUntil</c> and <c>:Features</c>. After the start the platform's
/// events change it: a new company (<see cref="Add"/>) and a changed one (<see cref="Update"/>). The rest of the code asks
/// this class and does not care where the list came from.
/// </summary>
public sealed partial class TenantCatalog
{
    public const string Section = "Tenancy";

    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, LeaseCoreTenant> _byId = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TenantState> _states = new(StringComparer.Ordinal);
    private LeaseCoreTenant[] _all = [];

    public TenantCatalog(IEnumerable<LeaseCoreTenant> tenants, IReadOnlyDictionary<string, TenantState>? states = null, bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        foreach (var tenant in tenants)
        {
            if (!Add(tenant, states?.GetValueOrDefault(tenant.Id) ?? TenantState.Working))
            {
                throw new InvalidOperationException($"Tenant {tenant.Id} is configured twice.");
            }
        }

        if (_all.Length == 0 && !allowEmpty)
        {
            throw new InvalidOperationException($"No tenants are configured: set {Section}:Tenants:0:Id and the connection string tenant-<id>.");
        }
    }

    /// <summary>Every tenant now: a snapshot, a company added later is not in a list taken before.</summary>
    public IReadOnlyList<LeaseCoreTenant> All => Volatile.Read(ref _all);

    /// <summary>The connection string of a tenant's database.</summary>
    public static string ConnectionName(string tenantId) => $"tenant-{tenantId}";

    /// <summary>The connection string of a database cluster: the companies of the platform's catalog live on one of them.</summary>
    public static string ClusterConnectionName(string cluster) => $"cluster-{cluster}";

    public LeaseCoreTenant? Find(string? id) => id is not null && _byId.TryGetValue(id, out var tenant) ? tenant : null;

    /// <summary>The company's status and plan now.</summary>
    public TenantState StateOf(LeaseCoreTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return _states[tenant.Id];
    }

    /// <summary>
    /// The company's staff works in it and its plan includes <paramref name="feature"/>: for code that has only the
    /// tenant's code, such as a message handler with its envelope's tenant.
    /// </summary>
    public bool Allows(string? tenantId, string feature) =>
        Find(tenantId) is { } tenant && StateOf(tenant) is { Works: true } state && state.Has(feature);

    /// <summary>A new company; <see langword="false"/> when the catalog has it already (its state is then left as it is).</summary>
    public bool Add(LeaseCoreTenant tenant, TenantState state)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            if (!_byId.TryAdd(tenant.Id, tenant))
            {
                return false;
            }

            _states[tenant.Id] = state;
            Volatile.Write(ref _all, [.. _all, tenant]);
            return true;
        }
    }

    /// <summary>
    /// The platform changed the company's status, plan or name. The next request, job tick and letter meet the new state;
    /// nothing is cached anywhere else. Where its database is changes by <see cref="Relocate"/>.
    /// </summary>
    public void Update(string tenantId, string name, TenantState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            var current = Find(tenantId) ?? throw new TenantRequiredException(tenantId);
            if (current.Name != name)
            {
                var renamed = new LeaseCoreTenant
                {
                    Id = current.Id,
                    Identifier = current.Identifier,
                    Name = name,
                    ConnectionString = current.ConnectionString,
                    Bucket = current.Bucket,
                    Demo = current.Demo,
                };
                _byId[tenantId] = renamed;
                Volatile.Write(ref _all, [.. _all.Select(t => t.Id == tenantId ? renamed : t)]);
            }

            _states[tenantId] = state;
        }
    }

    /// <summary>
    /// The company's database is now another one (a move, a restore with replacement) and this process is not restarted
    /// (<c>Tenancy:RestartOnMove</c> off, the tests): what is built per request and message (the DbContexts, the health
    /// check, the edit locks) follows the catalog; Marten's and Wolverine's stores keep the database they were given.
    /// </summary>
    public void Relocate(LeaseCoreTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        lock (_gate)
        {
            _ = Find(tenant.Id) ?? throw new TenantRequiredException(tenant.Id);
            _byId[tenant.Id] = tenant;
            Volatile.Write(ref _all, [.. _all.Select(t => t.Id == tenant.Id ? tenant : t)]);
        }
    }

    /// <summary>The platform deleted the company (docs/platform.md, «Удаление компании»): requests and job ticks meet it no more.</summary>
    public bool Remove(string tenantId)
    {
        lock (_gate)
        {
            if (!_byId.TryRemove(tenantId, out _))
            {
                return false;
            }

            _states.TryRemove(tenantId, out _);
            Volatile.Write(ref _all, [.. _all.Where(t => t.Id != tenantId)]);
            return true;
        }
    }

    /// <summary>The company's status or plan changed, its name did not: tests and the configuration's tenants.</summary>
    public void SetState(string tenantId, TenantState state) =>
        Update(tenantId, (Find(tenantId) ?? throw new TenantRequiredException(tenantId)).Name, state);

    /// <summary>The tenants of the platform's catalog when <c>ConnectionStrings:platform</c> is set, otherwise of the configuration.</summary>
    public static TenantCatalog From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return PlatformCatalog.IsConfigured(configuration)
            ? PlatformCatalog.Load(configuration)
            : FromConfiguration(configuration);
    }

    private static TenantCatalog FromConfiguration(IConfiguration configuration)
    {
        var tenants = new List<LeaseCoreTenant>();
        var states = new Dictionary<string, TenantState>(StringComparer.Ordinal);
        foreach (var section in configuration.GetSection($"{Section}:Tenants").GetChildren())
        {
            var id = section["Id"];
            if (!IsCode(id))
            {
                throw new InvalidOperationException(
                    $"{section.Path}:Id '{id}' is not a tenant code: lower-case latin letters, digits and dashes, 2 to 30 of them, a letter first.");
            }

            var connectionString = configuration.GetConnectionString(ConnectionName(id!))
                ?? throw new InvalidOperationException($"Tenant {id} has no database: set the connection string '{ConnectionName(id!)}'.");
            tenants.Add(new LeaseCoreTenant
            {
                Id = id!,
                Identifier = id!,
                Name = section["Name"] is { Length: > 0 } name ? name : id!,
                ConnectionString = connectionString,
                Bucket = section["Bucket"] is { Length: > 0 } bucket ? bucket : $"lc-{id}",

                // The configuration's tenants are of development and the tests: the demo data goes into them unless told otherwise.
                Demo = section.GetValue("Demo", true),
            });
            states[id!] = State(section);
        }

        return new TenantCatalog(tenants, states);
    }

    /// <summary>
    /// A company of the platform's catalog: its database is <see cref="TenantRecord.Database"/> on the cluster
    /// <see cref="TenantRecord.Cluster"/>, reached with the connection entered in the platform's registry
    /// (<see cref="PlatformCatalog.ClusterConnection"/>) or this API's own credentials of the cluster (<c>ConnectionStrings:cluster-&lt;cluster&gt;</c>),
    /// logged in as the company's own role when it has one (<see cref="TenantRecord.Role"/>, the password from OpenBao);
    /// its files and index are at the cluster's places of data (<see cref="DataSites"/>).
    /// </summary>
    public static LeaseCoreTenant TenantOf(TenantRecord record, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!IsCode(record.Id))
        {
            throw new InvalidOperationException($"'{record.Id}' is not a tenant code.");
        }

        var cluster = PlatformCatalog.ClusterConnection(configuration, record.Cluster)
            ?? configuration.GetConnectionString(ClusterConnectionName(record.Cluster))
            ?? throw new InvalidOperationException(
                $"Tenant {record.Id} lives on the cluster {record.Cluster}: enter its connection string in the platform's registry or set '{ClusterConnectionName(record.Cluster)}'.");
        var (storage, search) = DataSites.Of(configuration, record.Cluster);
        var database = new NpgsqlConnectionStringBuilder(cluster) { Database = record.Database };
        if (record.Role is { Length: > 0 } role)
        {
            // The company's own role (docs/multitenancy.md, «Роль на компанию»): it opens this database and no other.
            database.Username = role;
            database.Password = TenantSecrets.Password(configuration, record.Id);
        }

        return new LeaseCoreTenant
        {
            Id = record.Id,
            Identifier = record.Id,
            Name = record.Name,
            ConnectionString = Pooled(database, record.Cluster, configuration),
            Bucket = record.Bucket,
            Storage = storage,
            Search = search,
            Demo = record.Demo,
        };
    }

    /// <summary>
    /// The company's connection through the cluster's pool of connections (docs/operations.md, «Пул подключений»), when the
    /// cluster has one: the address entered in the platform's registry (<see cref="PlatformCatalog.ClusterPooler"/>) or
    /// <c>ConnectionStrings:cluster-&lt;cluster&gt;-pooler</c>, with the cluster's credentials. PgBouncer pools by transaction,
    /// so the connection does not reset the session on return: there is no session of its own to reset.
    /// </summary>
    private static string Pooled(NpgsqlConnectionStringBuilder direct, string cluster, IConfiguration configuration)
    {
        var address = PlatformCatalog.ClusterPooler(configuration, cluster)
            ?? (configuration.GetConnectionString(PoolerConnectionName(cluster)) is { Length: > 0 } pooler ? PoolerAddress(pooler) : null);
        if (address is null)
        {
            return direct.ConnectionString;
        }

        var (host, port) = address.Value;
        return new NpgsqlConnectionStringBuilder(direct.ConnectionString) { Host = host, Port = port, NoResetOnClose = true }.ConnectionString;
    }

    /// <summary>The connection string of a cluster's pool of connections: <c>cluster-&lt;cluster&gt;-pooler</c>.</summary>
    public static string PoolerConnectionName(string cluster) => $"{ClusterConnectionName(cluster)}-pooler";

    /// <summary>The host and port of a pool's connection string, of <c>host:port</c> or of a host alone (port 5432); <see langword="null"/> for a port that is not one.</summary>
    public static (string Host, int Port)? PoolerAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Contains('=', StringComparison.Ordinal))
        {
            var builder = new NpgsqlConnectionStringBuilder(value);
            return builder.Host is { Length: > 0 } host ? (host, builder.Port) : null;
        }

        // A host alone listens on PostgreSQL's port; a port that is not one names no pool.
        var colon = value.LastIndexOf(':');
        if (colon < 0)
        {
            return (value.Trim(), 5432);
        }

        return colon > 0 && int.TryParse(value[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536
            ? (value[..colon].Trim(), port)
            : null;
    }

    /// <summary>The status and plan of a record of the platform's catalog.</summary>
    public static TenantState StateOf(TenantRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!Enum.TryParse<TenantStatus>(record.Status, ignoreCase: true, out var status))
        {
            throw new InvalidOperationException($"Tenant {record.Id} has the status '{record.Status}': not one of {string.Join(", ", Enum.GetNames<TenantStatus>())}.");
        }

        // A function this version does not know yet is the platform's business: it is kept, nothing asks for it.
        return new TenantState(
            status, record.Reason, record.Since, record.DataKeptUntil, record.Features.ToHashSet(StringComparer.Ordinal), record.Plan, record.Quotas,
            record.UnpaidInvoice, record.Maintenance);
    }

    /// <summary>
    /// <c>:Status</c> (<see cref="TenantStatus"/>, Active by default), <c>:Reason</c>, <c>:Since</c>, <c>:DataKeptUntil</c>
    /// and <c>:Features</c>: a list (<c>:Features:0</c>…) or one line separated by commas; absent is every function.
    /// </summary>
    private static TenantState State(IConfigurationSection section)
    {
        var status = TenantStatus.Active;
        if (section["Status"] is { Length: > 0 } text && !Enum.TryParse(text, ignoreCase: true, out status))
        {
            throw new InvalidOperationException(
                $"{section.Path}:Status '{text}' is not one of {string.Join(", ", Enum.GetNames<TenantStatus>())}.");
        }

        var features = section.GetSection("Features") switch
        {
            { Value: { } line } => line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            var list when list.GetChildren().Any() => list.GetChildren().Select(c => c.Value ?? string.Empty).ToArray(),
            _ => null,
        };
        if (features?.FirstOrDefault(f => !Features.All.Contains(f)) is { } unknown)
        {
            throw new InvalidOperationException($"{section.Path}:Features names '{unknown}': not one of {string.Join(", ", Features.All)}.");
        }

        return new TenantState(
            status,
            section["Reason"] is { Length: > 0 } reason ? reason : null,
            section["Since"] is { Length: > 0 } since ? DateTimeOffset.Parse(since, CultureInfo.InvariantCulture) : null,
            section["DataKeptUntil"] is { Length: > 0 } kept ? DateOnly.Parse(kept, CultureInfo.InvariantCulture) : null,
            features?.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>A tenant code: lower-case latin letters, digits and dashes, 2 to 30 of them, a letter first.</summary>
    public static bool IsCode(string? id) => id is not null && Code().IsMatch(id);

    [GeneratedRegex("^[a-z][a-z0-9-]{1,29}$")]
    private static partial Regex Code();
}
