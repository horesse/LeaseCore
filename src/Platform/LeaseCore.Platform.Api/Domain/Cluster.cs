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
/// A database cluster of the registry (C1, C2). The platform connects to it with the connection string
/// <c>ConnectionStrings:cluster-&lt;code&gt;</c>, a secret of the deployment that the registry never stores; the registry
/// keeps what the platform decides by: its tier, how many databases it takes and whether new companies go there.
/// </summary>
public sealed class Cluster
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
