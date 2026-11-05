using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Platform.Api.Domain;

/// <summary>Where the databases of companies live (docs/platform.md, «Кластеры»).</summary>
public enum ClusterTier
{
    /// <summary>A PostgreSQL cluster of the platform with the databases of many companies.</summary>
    Shared,

    /// <summary>A cluster of the platform for one company (the paid function <c>dedicated-cluster</c>).</summary>
    Dedicated,

    /// <summary>The company's own server: the platform only checks that it answers.</summary>
    TenantServer,
}

/// <summary>
/// A database cluster of the registry (C1, C2). The platform and LeaseCore connect to it with the connection string the
/// engineer entered (<see cref="SealedConnection"/>, sealed under <c>Clusters:Key</c>) or, without one, with
/// <c>ConnectionStrings:cluster-&lt;code&gt;</c> of the deployment. The registry keeps what the platform decides by: its
/// tier, how many databases it takes and whether new companies go there.
/// </summary>
public sealed partial class Cluster
{
    private Cluster()
    {
    }

    /// <summary>The cluster's code, the suffix of its connection string. Never changes.</summary>
    public string Id { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public ClusterTier Tier { get; private set; }

    /// <summary>The data centre or the region, for the administrators.</summary>
    public string? Location { get; private set; }

    /// <summary>The size of its disk: the share of it the companies' databases take is shown on C1.</summary>
    public int? DiskGb { get; private set; }

    /// <summary>How many companies' databases it takes; a dedicated cluster or a company's server takes one.</summary>
    public int MaxDatabases { get; private set; }

    /// <summary>New companies may be placed on it (<see cref="ClusterPlacement"/>).</summary>
    public bool AcceptsTenants { get; private set; }

    public string? Note { get; private set; }

    /// <summary>
    /// The connection string entered in the registry, sealed (<see cref="Contracts.ClusterSecrets"/>); <see langword="null"/>
    /// when the deployment's configuration has it.
    /// </summary>
    public string? SealedConnection { get; private set; }

    /// <summary>Where the entered connection goes, without the password: <c>postgres@pg-2.internal:5432</c>.</summary>
    public string? ConnectionDisplay { get; private set; }

    /// <summary>
    /// The address (<c>host:port</c>) of the pool of connections in front of the cluster (docs/operations.md, «Пул
    /// подключений»): PgBouncer by transaction, CloudNativePG's <c>Pooler</c> on the stand. LeaseCore reaches the companies'
    /// databases through it with the cluster's credentials; the platform, the moves and the restores go to the server
    /// directly. <see langword="null"/>: the configuration's <c>ConnectionStrings:cluster-&lt;code&gt;-pooler</c>, or none.
    /// </summary>
    public string? Pooler { get; private set; }

    /// <summary>
    /// The S3 storage of the companies' files on this cluster, entered in the registry and sealed (docs/operations.md,
    /// «Места данных»); <see langword="null"/>: the configuration's <c>ConnectionStrings:cluster-&lt;code&gt;-storage</c>, or
    /// the deployment's shared storage.
    /// </summary>
    public string? SealedStorage { get; private set; }

    /// <summary>Where the entered storage is, without its keys.</summary>
    public string? StorageDisplay { get; private set; }

    /// <summary>The Elasticsearch of the companies' index on this cluster, entered in the registry and sealed; <see langword="null"/>: the configuration's or the shared one.</summary>
    public string? SealedSearch { get; private set; }

    /// <summary>Where the entered Elasticsearch is, without its password.</summary>
    public string? SearchDisplay { get; private set; }

    /// <summary>
    /// The PostgreSQL settings the engineer set from the platform (<see cref="Clusters.ClusterSettings"/>): a CloudNativePG
    /// cluster keeps them in its spec, a server of its own in <c>postgresql.auto.conf</c> (<c>ALTER SYSTEM</c>). The
    /// registry remembers them for the tab and the journal; the server's own value is the one in force.
    /// </summary>
    public Dictionary<string, string> Settings { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = null!;

    public static Cluster Register(
        string id, string name, ClusterTier tier, string? location, int? diskGb, int maxDatabases, bool acceptsTenants, string? note,
        DateTimeOffset at, string by)
    {
        var cluster = new Cluster { Id = id, CreatedAt = at, CreatedBy = by };
        cluster.Update(name, tier, location, diskGb, maxDatabases, acceptsTenants, note);
        return cluster;
    }

    public void Update(string name, ClusterTier tier, string? location, int? diskGb, int maxDatabases, bool acceptsTenants, string? note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (maxDatabases < 1)
        {
            throw new DomainException("Кластер должен принимать хотя бы одну базу.");
        }

        if (tier != ClusterTier.Shared && maxDatabases != 1)
        {
            throw new DomainException("Выделенный кластер и сервер арендатора держат базу одной компании.");
        }

        if (tier != ClusterTier.Shared && acceptsTenants)
        {
            throw new DomainException("Новые компании размещаются только на общих кластерах.");
        }

        Name = name.Trim();
        Tier = tier;
        Location = string.IsNullOrWhiteSpace(location) ? null : location.Trim();
        DiskGb = diskGb is > 0 ? diskGb : null;
        MaxDatabases = maxDatabases;
        AcceptsTenants = acceptsTenants;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    /// <summary>The connection the engineer entered, sealed, and where it goes; <see langword="null"/> goes back to the configuration's.</summary>
    public void Connect(string? sealedConnection, string? display)
    {
        SealedConnection = sealedConnection;
        ConnectionDisplay = sealedConnection is null ? null : display;
    }

    /// <summary>
    /// The places of the companies' files and search on the cluster, sealed, and where they are; a <see langword="null"/>
    /// one goes back to the configuration's. Only an empty cluster changes them: the files and the index of the companies
    /// on it would stay behind at the old places.
    /// </summary>
    public void UseSites(int databases, (string Sealed, string Display)? storage, (string Sealed, string Display)? search)
    {
        if (databases > 0)
        {
            throw new DomainException("Места файлов и поиска меняются только у кластера без баз компаний: перенесите компании, затем поменяйте.");
        }

        (SealedStorage, StorageDisplay) = storage is { } s ? (s.Sealed, s.Display) : (null, null);
        (SealedSearch, SearchDisplay) = search is { } e ? (e.Sealed, e.Display) : (null, null);
    }

    /// <summary>The address of the pool of connections in front of the cluster; <see langword="null"/> goes back to the configuration's.</summary>
    public void UsePooler(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            Pooler = null;
            return;
        }

        var text = address.Trim();
        if (!PoolerAddress().IsMatch(text))
        {
            throw new DomainException("Адрес пула подключений: хост и порт, например pg-2-pooler.internal:5432.");
        }

        Pooler = text;
    }

    /// <summary>Records a PostgreSQL setting set from the registry; <see langword="null"/> when it went back to the server's default.</summary>
    public void Set(string setting, string? value)
    {
        if (value is null)
        {
            Settings.Remove(setting);
        }
        else
        {
            Settings[setting] = value;
        }
    }

    /// <summary>
    /// The cluster leaves the registry only empty: no company's database on it, including the closed ones the catalog
    /// still names, and no move or restore that goes through it.
    /// </summary>
    public void EnsureRemovable(int databases, int moves, int restores)
    {
        if (databases > 0)
        {
            throw new DomainException($"На кластере {Id} базы компаний ({databases}): сначала перенесите их на другой кластер.");
        }

        if (moves > 0 || restores > 0)
        {
            throw new DomainException($"Через кластер {Id} идёт перенос или восстановление: дождитесь конца или отмените.");
        }
    }

    /// <summary>The cluster of a catalog from before the registry: a shared one under its connection's name.</summary>
    public static Cluster Existing(string id, DateTimeOffset at) =>
        Register(id, id == Tenant.SharedCluster ? "Общий кластер" : id, ClusterTier.Shared, null, null, 40, true, null, at, "seed");

    /// <summary>A cluster the deployment has a connection to and the registry does not know: a dedicated one, the engineer edits it in C2.</summary>
    public static Cluster Configured(string id, DateTimeOffset at) =>
        id == Tenant.SharedCluster ? Existing(id, at) : Register(id, id, ClusterTier.Dedicated, null, null, 1, false, null, at, "seed");

    public static string Title(ClusterTier tier) => tier switch
    {
        ClusterTier.Shared => "Общий кластер",
        ClusterTier.Dedicated => "Выделенный кластер",
        _ => "Сервер арендатора",
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-]{0,252}:[0-9]{1,5}$")]
    private static partial System.Text.RegularExpressions.Regex PoolerAddress();
}

/// <summary>Where a new company goes (C1, «Куда идут новые базы»): a pure function, the registration asks it.</summary>
public static class ClusterPlacement
{
    /// <summary>
    /// The shared cluster that takes new companies and has room, the least full first (by the share of its databases),
    /// then by code. <see langword="null"/> when there is none.
    /// </summary>
    public static Cluster? Choose(IEnumerable<Cluster> clusters, IReadOnlyDictionary<string, int> databases)
    {
        ArgumentNullException.ThrowIfNull(clusters);
        ArgumentNullException.ThrowIfNull(databases);
        return clusters
            .Where(c => c is { Tier: ClusterTier.Shared, AcceptsTenants: true } && databases.GetValueOrDefault(c.Id) < c.MaxDatabases)
            .OrderBy(c => (double)databases.GetValueOrDefault(c.Id) / c.MaxDatabases)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
