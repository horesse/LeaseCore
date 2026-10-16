namespace LeaseCore.Platform.Api.Backups;

/// <summary>
/// The backups of the database clusters (docs/operations.md, «Резервные копии и восстановление»): their state for C2 and T5,
/// a copy taken now, and a company's database raised from them as it was at a moment. On a Kubernetes stand they are
/// CloudNativePG's (<see cref="CloudNativePgBackups"/>); a cluster without a provider has none, and the platform says so.
/// </summary>
public interface IClusterBackups
{
    /// <summary>The cluster's backups are known to the platform: it can show and restore them.</summary>
    bool IsConfigured(string cluster);

    /// <summary>What the cluster's backups are now: the window a restore can reach, the last copies, the WAL archive.</summary>
    Task<ClusterBackupState> StateAsync(string cluster, CancellationToken ct);

    /// <summary>A full copy of the cluster now, beside the nightly one. Returns its name.</summary>
    Task<string> BackupNowAsync(string cluster, CancellationToken ct);

    /// <summary>
    /// Raises <see cref="RecoveryRequest.CopyDatabase"/> on the company's cluster: its database as it was at
    /// <see cref="RecoveryRequest.At"/>. Starts what is not started and reports how far it is: called again until it is
    /// <see cref="RecoveryPhase.Ready"/> or <see cref="RecoveryPhase.Failed"/>.
    /// </summary>
    Task<RecoveryProgress> RecoverAsync(RecoveryRequest request, CancellationToken ct);

    /// <summary>Removes what the recovery raised beside the copy (the temporary cluster, the copying job).</summary>
    Task CleanupAsync(RecoveryRequest request, CancellationToken ct);
}

/// <summary>A company's database raised as it was at a moment.</summary>
/// <param name="Name">The restore's name, also of what it raises (a cluster <c>pitr-&lt;name&gt;</c>): latin, digits, hyphens.</param>
/// <param name="Cluster">The company's cluster: the one backed up, and the one the copy goes to.</param>
/// <param name="Database">The company's database in the backup.</param>
/// <param name="CopyDatabase">The copy's name on <paramref name="Cluster"/>.</param>
/// <param name="At">The moment, UTC.</param>
public sealed record RecoveryRequest(string Name, string Cluster, string Database, string CopyDatabase, DateTimeOffset At);

public enum RecoveryPhase
{
    /// <summary>The cluster of the backup is raised at the moment: the base copy, then the WAL up to it.</summary>
    Recovering,

    /// <summary>The company's database is copied from it beside the current one.</summary>
    Copying,

    /// <summary>The copy is on the company's cluster.</summary>
    Ready,

    /// <summary>The recovery stopped; <see cref="RecoveryProgress.Error"/> says why.</summary>
    Failed,
}

/// <summary>How far a recovery is, in words for the engineer.</summary>
public sealed record RecoveryProgress(RecoveryPhase Phase, string Text, string? Error = null);

/// <summary>A full copy of a cluster.</summary>
/// <param name="Phase">CloudNativePG's phase: <c>completed</c>, <c>failed</c>, <c>running</c> and the like.</param>
/// <param name="Scheduled">Taken by the schedule, not by hand.</param>
public sealed record BackupRecord(string Name, string Phase, DateTimeOffset? StartedAt, DateTimeOffset? StoppedAt, bool Scheduled, string? Error);

/// <summary>The backups of a cluster now (C2, T5).</summary>
/// <param name="Configured">The platform knows the cluster's backups; otherwise <paramref name="Error"/> says why.</param>
/// <param name="FirstPoint">The earliest moment a restore reaches: the oldest full copy kept.</param>
/// <param name="LastBackup">The last full copy that succeeded.</param>
/// <param name="LastFailedBackup">The last full copy that failed.</param>
/// <param name="Archiving">The WAL is archived: a restore reaches up to a few minutes ago.</param>
/// <param name="ArchivingError">Why the WAL is not archived.</param>
/// <param name="Retention">How long the copies are kept, as CloudNativePG writes it (<c>30d</c>).</param>
/// <param name="Schedule">The schedule of the full copies (cron with seconds).</param>
/// <param name="NextBackup">When the schedule takes the next one.</param>
/// <param name="Destination">Where the copies go (the bucket and its path).</param>
/// <param name="Image">The PostgreSQL image of the cluster.</param>
/// <param name="Instances">The cluster's instances, and how many of them are ready.</param>
/// <param name="Backups">The last full copies, newest first.</param>
public sealed record ClusterBackupState(
    bool Configured, string? Error, DateTimeOffset? FirstPoint, DateTimeOffset? LastBackup, DateTimeOffset? LastFailedBackup, bool Archiving,
    string? ArchivingError, string? Retention, string? Schedule, DateTimeOffset? NextBackup, string? Destination, string? Image, int? Instances,
    int? ReadyInstances, IReadOnlyList<BackupRecord> Backups)
{
    public static ClusterBackupState NotConfigured(string error) =>
        new(false, error, null, null, null, false, null, null, null, null, null, null, null, null, []);

    /// <summary>Whether a restore can reach <paramref name="at"/>: after the oldest copy, and no later than now.</summary>
    public bool Reaches(DateTimeOffset at, DateTimeOffset now) => Configured && FirstPoint is { } first && at >= first && at <= now;
}

/// <summary>
/// The configuration of the backups (<c>Backups</c>): <c>Provider</c> is <c>CloudNativePG</c> on a Kubernetes stand, and
/// <c>Clusters:&lt;id&gt;</c> names the CloudNativePG cluster and object store of each cluster of the registry.
/// </summary>
public sealed class BackupOptions
{
    public const string Section = "Backups";

    public const string CloudNativePg = "CloudNativePG";

    public string? Provider { get; set; }

    /// <summary>The namespace of the clusters; the platform's own when it runs in Kubernetes.</summary>
    public string? Namespace { get; set; }

    /// <summary>How long the database a restore replaced, or the copy it raised beside, is kept before the platform drops it.</summary>
    public int KeepDays { get; set; } = 7;

    public Dictionary<string, BackupCluster> Clusters { get; set; } = [];
}

/// <summary>A cluster of the registry as CloudNativePG knows it.</summary>
public sealed class BackupCluster
{
    /// <summary>The CloudNativePG <c>Cluster</c>; its server's name in the object store too.</summary>
    public string Name { get; set; } = "";

    /// <summary>The Barman Cloud plugin's <c>ObjectStore</c> it archives to.</summary>
    public string ObjectStore { get; set; } = "";
}

/// <summary>The clusters have no backups the platform knows of: <c>dotnet run</c>, compose, a stand without CloudNativePG.</summary>
public sealed class NoClusterBackups : IClusterBackups
{
    private const string Why = "Резервные копии ведёт CloudNativePG в Kubernetes; у этого кластера их нет.";

    public bool IsConfigured(string cluster) => false;

    public Task<ClusterBackupState> StateAsync(string cluster, CancellationToken ct) => Task.FromResult(ClusterBackupState.NotConfigured(Why));

    public Task<string> BackupNowAsync(string cluster, CancellationToken ct) => throw new InvalidOperationException(Why);

    public Task<RecoveryProgress> RecoverAsync(RecoveryRequest request, CancellationToken ct) =>
        Task.FromResult(new RecoveryProgress(RecoveryPhase.Failed, Why, Why));

    public Task CleanupAsync(RecoveryRequest request, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>The namespace the platform's pod runs in, from its service account; <see langword="null"/> outside Kubernetes.</summary>
internal static class KubernetesNamespace
{
    private const string File = "/var/run/secrets/kubernetes.io/serviceaccount/namespace";

    public static string? Current() => System.IO.File.Exists(File) ? System.IO.File.ReadAllText(File).Trim() : null;
}
