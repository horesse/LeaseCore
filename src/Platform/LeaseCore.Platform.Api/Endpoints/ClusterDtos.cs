using FluentValidation;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>What the cluster answers now (C1, C2): reachable, version, sessions, the disk its companies take.</summary>
/// <param name="Reachable">The platform connected to it.</param>
/// <param name="Version">PostgreSQL's version.</param>
/// <param name="WalLevel"><c>logical</c>: a company can move away from it.</param>
/// <param name="Connections">Open sessions of the server.</param>
/// <param name="MaxConnections">The server's limit of sessions.</param>
/// <param name="LatencyMs">How long the check took.</param>
/// <param name="SizeBytes">What the companies' databases take on its disk.</param>
/// <param name="Error">Why it did not answer.</param>
public sealed record ClusterHealthDto(
    bool Reachable, string? Version, string? WalLevel, int Connections, int MaxConnections, int LatencyMs, long SizeBytes, string? Error)
{
    internal static ClusterHealthDto From(ClusterState s) =>
        new(s.Reachable, s.Version, s.WalLevel, s.Connections, s.MaxConnections, s.LatencyMs, s.SizeBytes, s.Error);
}

/// <summary>A cluster of the registry (C1).</summary>
/// <param name="Databases">The companies' databases on it.</param>
/// <param name="NextForNewTenants">New companies go to it now (<see cref="ClusterPlacement"/>).</param>
/// <param name="Connection">Where the connection entered in the registry goes, without the password; <see langword="null"/> when it is the configuration's.</param>
/// <param name="Pooler">The pool of connections the companies' traffic goes through (<c>host:port</c>); <see langword="null"/>: straight to the server.</param>
/// <param name="PoolerRegistered">The pool's address is the registry's, not the configuration's.</param>
/// <param name="Storage">Where the companies' files on it are kept, without keys; <see langword="null"/>: the deployment's shared storage.</param>
/// <param name="StorageRegistered">The storage is the registry's, not the configuration's.</param>
/// <param name="Search">Where the companies' index on it is, without the password; <see langword="null"/>: the deployment's shared Elasticsearch.</param>
/// <param name="SearchRegistered">The Elasticsearch is the registry's, not the configuration's.</param>
public sealed record ClusterRowDto(
    string Id, string Name, ClusterTier Tier, string? Location, int? DiskGb, int MaxDatabases, bool AcceptsTenants, string? Note,
    int Databases, bool NextForNewTenants, ClusterHealthDto Health, string? Connection, string? Pooler, bool PoolerRegistered,
    string? Storage, bool StorageRegistered, string? Search, bool SearchRegistered);

/// <summary>A company's database on a cluster (C2).</summary>
/// <param name="SizeBytes">Its size; <see langword="null"/> when the cluster did not answer or the database is not there yet.</param>
/// <param name="ReadOnly">It refuses writes: the source of a move after the switch.</param>
public sealed record ClusterDatabaseDto(
    string TenantId, string TenantName, TenantStatus Status, string Database, long? SizeBytes, int? Connections, bool ReadOnly, string? Maintenance);

/// <summary>A move between clusters (C2, T3).</summary>
/// <param name="Copied">Tables copied and following, of <paramref name="Tables"/>.</param>
/// <param name="KeepUntil">The source database, read-only after the switch, is dropped after it.</param>
/// <param name="PurgedAt">When the source database was dropped.</param>
/// <param name="Files">Files copied to the target's storage (docs/operations.md, «Места данных»); none where the clusters share it.</param>
public sealed record MoveDto(
    string Id, string TenantId, string FromCluster, string ToCluster, string Database, MoveStep Step, string StepTitle, string? Error,
    int Retries, int Copied, int Tables, DateTimeOffset StartedAt, string StartedBy, DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt,
    DateTimeOffset? KeepUntil, DateTimeOffset? PurgedAt, int Files)
{
    internal static MoveDto From(TenantMove m) => new(
        m.Id, m.TenantId, m.FromCluster, m.ToCluster, m.Database, m.Step, TenantMove.Title(m.Step), m.Error, m.Retries, m.Copied, m.Tables,
        m.StartedAt, m.StartedBy, m.UpdatedAt, m.FinishedAt, m.KeepUntil, m.PurgedAt, m.Files);

    /// <summary>The move still runs or waits for a retry.</summary>
    public bool Active => Step is not (MoveStep.Done or MoveStep.Cancelled);
}

/// <summary>The card of a cluster (C2): the registry's record, its state, the companies on it and the moves to and from it.</summary>
public sealed record ClusterCardDto(ClusterRowDto Cluster, IReadOnlyList<ClusterDatabaseDto> Databases, IReadOnlyList<MoveDto> Moves);

/// <summary>A new cluster of the registry.</summary>
/// <param name="ConnectionString">
/// The administrative connection string; kept sealed in the registry. Without it the platform takes <c>ConnectionStrings:cluster-&lt;id&gt;</c>.
/// </param>
/// <param name="Pooler">The address (<c>host:port</c>) of the pool of connections in front of it, for the companies' traffic.</param>
public sealed record CreateClusterRequest(
    string Id, string Name, ClusterTier Tier, string? Location, int? DiskGb, int MaxDatabases, bool AcceptsTenants, string? Note,
    string? ConnectionString = null, string? Pooler = null);

public sealed record UpdateClusterRequest(string Name, ClusterTier Tier, string? Location, int? DiskGb, int MaxDatabases, bool AcceptsTenants, string? Note);

/// <summary>
/// A new connection string of the cluster in the registry and the address of its pool of connections;
/// <see langword="null"/> goes back to the configuration's.
/// </summary>
public sealed record ConnectClusterRequest(string? ConnectionString, string? Pooler = null);

/// <summary>
/// The places of the companies' files and search on a cluster: <paramref name="Storage"/> is
/// <c>Endpoint=http://host:9000;AccessKey=…;SecretKey=…</c>, <paramref name="Search"/> an Elasticsearch address; empty goes
/// back to the configuration's.
/// </summary>
public sealed record ClusterSitesRequest(string? Storage, string? Search);

public sealed class ClusterSitesRequestValidator : AbstractValidator<ClusterSitesRequest>
{
    public ClusterSitesRequestValidator()
    {
        RuleFor(r => r.Storage).MaximumLength(1000);
        RuleFor(r => r.Search).MaximumLength(1000);
    }
}

/// <summary>Moves the company's database to <paramref name="Cluster"/>.</summary>
public sealed record MoveTenantRequest(string Cluster);

public sealed partial class CreateClusterRequestValidator : AbstractValidator<CreateClusterRequest>
{
    public CreateClusterRequestValidator()
    {
        RuleFor(r => r.Id).Matches(Code()).WithMessage("Код: латинские строчные буквы, цифры и дефис, от 2 до 40 знаков, первая буква.");
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Location).MaximumLength(100);
        RuleFor(r => r.Note).MaximumLength(500);
        RuleFor(r => r.MaxDatabases).InclusiveBetween(1, 1000);
        RuleFor(r => r.DiskGb).InclusiveBetween(1, 1_000_000).When(r => r.DiskGb is not null);
        RuleFor(r => r.ConnectionString).MaximumLength(1000);
        RuleFor(r => r.Pooler).MaximumLength(260);
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z][a-z0-9-]{1,39}$")]
    private static partial System.Text.RegularExpressions.Regex Code();
}

public sealed class UpdateClusterRequestValidator : AbstractValidator<UpdateClusterRequest>
{
    public UpdateClusterRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Location).MaximumLength(100);
        RuleFor(r => r.Note).MaximumLength(500);
        RuleFor(r => r.MaxDatabases).InclusiveBetween(1, 1000);
        RuleFor(r => r.DiskGb).InclusiveBetween(1, 1_000_000).When(r => r.DiskGb is not null);
    }
}

public sealed class ConnectClusterRequestValidator : AbstractValidator<ConnectClusterRequest>
{
    public ConnectClusterRequestValidator()
    {
        RuleFor(r => r.ConnectionString).MaximumLength(1000);
        RuleFor(r => r.Pooler).MaximumLength(260);
    }
}

public sealed class MoveTenantRequestValidator : AbstractValidator<MoveTenantRequest>
{
    public MoveTenantRequestValidator() => RuleFor(r => r.Cluster).NotEmpty().MaximumLength(60);
}
