using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using k8s;
using k8s.Autorest;
using k8s.Models;
using Microsoft.Extensions.Options;

namespace LeaseCore.Platform.Api.Backups;

/// <summary>
/// The backups of CloudNativePG (docs/operations.md, «Резервные копии и восстановление»): every cluster archives its WAL and
/// takes full copies into its <c>ObjectStore</c> through the Barman Cloud plugin. The platform reads their state from the
/// Kubernetes API, asks for a copy with a <c>Backup</c>, and restores a company at a moment with a cluster of its own
/// raised from the store and a Job that copies the company's database back (<see cref="RecoveryManifests"/>). Its service
/// account may read and create these in its namespace (the chart's Role).
/// </summary>
public sealed class CloudNativePgBackups(IKubernetes kubernetes, IOptions<BackupOptions> options, TimeProvider clock) : IClusterBackups
{
    private const string BarmanGroup = "barmancloud.cnpg.io";

    private const string BarmanVersion = "v1";

    private readonly BackupOptions _options = options.Value;

    private string Namespace => _options.Namespace is { Length: > 0 } ns ? ns : "default";

    public bool IsConfigured(string cluster) => _options.Clusters.TryGetValue(cluster, out var c) && c.Name.Length > 0 && c.ObjectStore.Length > 0;

    public async Task<ClusterBackupState> StateAsync(string cluster, CancellationToken ct)
    {
        if (!_options.Clusters.TryGetValue(cluster, out var origin) || !IsConfigured(cluster))
        {
            return ClusterBackupState.NotConfigured($"Для кластера {cluster} не задан кластер CloudNativePG (Backups:Clusters:{cluster}).");
        }

        try
        {
            var source = await GetAsync(RecoveryManifests.Group, RecoveryManifests.Version, "clusters", origin.Name, ct)
                ?? throw new InvalidOperationException($"Кластера CloudNativePG {origin.Name} нет в пространстве {Namespace}.");
            var store = await GetAsync(BarmanGroup, BarmanVersion, "objectstores", origin.ObjectStore, ct);
            var window = store?["status"]?["serverRecoveryWindow"]?[origin.Name];
            var archiving = Condition(source, "ContinuousArchiving");
            var schedule = (await ListAsync(RecoveryManifests.Group, RecoveryManifests.Version, "scheduledbackups", null, ct))
                .FirstOrDefault(s => (string?)s["spec"]?["cluster"]?["name"] == origin.Name);
            var backups = (await ListAsync(RecoveryManifests.Group, RecoveryManifests.Version, "backups", $"cnpg.io/cluster={origin.Name}", ct))
                .Select(Record)
                .OrderByDescending(b => b.StartedAt ?? DateTimeOffset.MaxValue)
                .Take(10)
                .ToList();
            return new ClusterBackupState(
                true, null, Time(window?["firstRecoverabilityPoint"]), Time(window?["lastSuccessfulBackupTime"]), Time(window?["lastFailedBackupTime"]),
                archiving?.Status == "True", archiving?.Status == "False" ? archiving?.Message : null, (string?)store?["spec"]?["retentionPolicy"],
                (string?)schedule?["spec"]?["schedule"], Time(schedule?["status"]?["nextScheduleTime"]),
                (string?)store?["spec"]?["configuration"]?["destinationPath"], (string?)source["spec"]?["imageName"], (int?)source["spec"]?["instances"],
                (int?)source["status"]?["readyInstances"] ?? 0, backups);
        }
        catch (Exception e) when (e is HttpOperationException or HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            return ClusterBackupState.NotConfigured($"Kubernetes не ответил о кластере {origin.Name}: {Message(e)}");
        }
    }

    public async Task<string> BackupNowAsync(string cluster, CancellationToken ct)
    {
        var origin = Origin(cluster);
        var name = $"{origin.Name}-manual-{clock.GetUtcNow():yyyyMMddHHmmss}";
        await kubernetes.CustomObjects.CreateNamespacedCustomObjectAsync(
            RecoveryManifests.Backup(name, origin), RecoveryManifests.Group, RecoveryManifests.Version, Namespace, "backups", cancellationToken: ct);
        return name;
    }

    public async Task<RecoveryProgress> RecoverAsync(RecoveryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var origin = Origin(request.Cluster);
        try
        {
            var source = await GetAsync(RecoveryManifests.Group, RecoveryManifests.Version, "clusters", origin.Name, ct)
                ?? throw new InvalidOperationException($"Кластера CloudNativePG {origin.Name} нет в пространстве {Namespace}.");
            var name = RecoveryManifests.ClusterName(request.Name);
            var recovery = await GetAsync(RecoveryManifests.Group, RecoveryManifests.Version, "clusters", name, ct);
            if (recovery is null)
            {
                await kubernetes.CustomObjects.CreateNamespacedCustomObjectAsync(
                    RecoveryManifests.RecoveryCluster(request.Name, source, origin, request.At), RecoveryManifests.Group, RecoveryManifests.Version,
                    Namespace, "clusters", cancellationToken: ct);
                return new RecoveryProgress(RecoveryPhase.Recovering, $"Кластер {name} поднимается из копии");
            }

            if ((int?)recovery["status"]?["readyInstances"] is not > 0)
            {
                if (await FailedJobAsync($"{name}-1-full-recovery", ct) is { } failed)
                {
                    return new RecoveryProgress(RecoveryPhase.Failed, $"Кластер {name} не поднялся из копии", failed);
                }

                var phase = (string?)recovery["status"]?["phase"];
                return new RecoveryProgress(RecoveryPhase.Recovering, $"Кластер {name} поднимается из копии{(phase is null ? "" : $": {phase}")}");
            }

            var jobName = RecoveryManifests.JobName(request.Name);
            var job = await ReadJobAsync(jobName, ct);
            if (job is null)
            {
                var manifest = RecoveryManifests.CopyJob(request.Name, source, origin, request.Database, request.CopyDatabase);
                await kubernetes.BatchV1.CreateNamespacedJobAsync(KubernetesJson.Deserialize<V1Job>(manifest.ToJsonString()), Namespace, cancellationToken: ct);
                return new RecoveryProgress(RecoveryPhase.Copying, $"База {request.Database} копируется в {request.CopyDatabase}");
            }

            if (job.Status?.Succeeded is > 0)
            {
                return new RecoveryProgress(RecoveryPhase.Ready, $"База {request.CopyDatabase} поднята на кластере {request.Cluster}");
            }

            if (await FailedJobAsync(jobName, ct) is { } error)
            {
                return new RecoveryProgress(RecoveryPhase.Failed, $"Копирование {request.Database} не удалось", error);
            }

            return new RecoveryProgress(RecoveryPhase.Copying, $"База {request.Database} копируется в {request.CopyDatabase}");
        }
        catch (Exception e) when (e is HttpOperationException or HttpRequestException or InvalidOperationException)
        {
            return new RecoveryProgress(RecoveryPhase.Failed, "Kubernetes отказал", Message(e));
        }
    }

    public async Task CleanupAsync(RecoveryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            await kubernetes.BatchV1.DeleteNamespacedJobAsync(
                RecoveryManifests.JobName(request.Name), Namespace, propagationPolicy: "Background", cancellationToken: ct);
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
        }

        try
        {
            // The cluster's PVCs and pods belong to it: Kubernetes removes them with it.
            await kubernetes.CustomObjects.DeleteNamespacedCustomObjectAsync(
                RecoveryManifests.Group, RecoveryManifests.Version, Namespace, "clusters", RecoveryManifests.ClusterName(request.Name), cancellationToken: ct);
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    private BackupCluster Origin(string cluster) =>
        _options.Clusters.TryGetValue(cluster, out var origin) && IsConfigured(cluster)
            ? origin
            : throw new InvalidOperationException($"Для кластера {cluster} не заданы резервные копии (Backups:Clusters:{cluster}).");

    private async Task<JsonNode?> GetAsync(string group, string version, string plural, string name, CancellationToken ct)
    {
        try
        {
            return Node(await kubernetes.CustomObjects.GetNamespacedCustomObjectAsync(group, version, Namespace, plural, name, ct));
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task<List<JsonNode>> ListAsync(string group, string version, string plural, string? labels, CancellationToken ct)
    {
        var list = Node(await kubernetes.CustomObjects.ListNamespacedCustomObjectAsync(group, version, Namespace, plural, labelSelector: labels, cancellationToken: ct));
        return list?["items"]?.AsArray().Where(i => i is not null).Select(i => i!).ToList() ?? [];
    }

    private async Task<V1Job?> ReadJobAsync(string name, CancellationToken ct)
    {
        try
        {
            return await kubernetes.BatchV1.ReadNamespacedJobAsync(name, Namespace, cancellationToken: ct);
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>The Job gave up: why, with the last lines its pod wrote.</summary>
    private async Task<string?> FailedJobAsync(string name, CancellationToken ct)
    {
        var job = await ReadJobAsync(name, ct);
        var failed = job?.Status?.Conditions?.FirstOrDefault(c => c.Type == "Failed" && c.Status == "True");
        if (failed is null)
        {
            return null;
        }

        var log = "";
        var pods = await kubernetes.CoreV1.ListNamespacedPodAsync(Namespace, labelSelector: $"job-name={name}", cancellationToken: ct);
        if (pods.Items.OrderByDescending(p => p.Metadata.CreationTimestamp).FirstOrDefault() is { } pod)
        {
            try
            {
                await using var stream = await kubernetes.CoreV1.ReadNamespacedPodLogAsync(pod.Metadata.Name, Namespace, tailLines: 15, cancellationToken: ct);
                using var reader = new StreamReader(stream);
                log = (await reader.ReadToEndAsync(ct)).Trim();
            }
            catch (HttpOperationException)
            {
                // The pod is gone already: the condition's reason is all there is.
            }
        }

        return $"Job {name}: {failed.Reason} {failed.Message}".Trim() + (log.Length > 0 ? $"\n{log}" : "");
    }

    private static BackupRecord Record(JsonNode backup) => new(
        (string)backup["metadata"]!["name"]!,
        (string?)backup["status"]?["phase"] ?? "pending",
        Time(backup["status"]?["startedAt"]),
        Time(backup["status"]?["stoppedAt"]),
        backup["metadata"]?["labels"]?["cnpg.io/scheduled-backup"] is not null,
        (string?)backup["status"]?["error"]);

    private static (string? Status, string? Message)? Condition(JsonNode cluster, string type) =>
        cluster["status"]?["conditions"]?.AsArray().FirstOrDefault(c => (string?)c?["type"] == type) is { } c
            ? ((string?)c["status"], (string?)c["message"])
            : null;

    private static DateTimeOffset? Time(JsonNode? value) =>
        value is null ? null : DateTimeOffset.Parse((string)value!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static JsonNode? Node(object value) => value is JsonElement element ? JsonNode.Parse(element.GetRawText()) : JsonSerializer.SerializeToNode(value);

    private static string Message(Exception e) => e is HttpOperationException http && http.Response?.Content is { Length: > 0 } content
        ? $"{(int)http.Response.StatusCode} {content[..Math.Min(content.Length, 500)]}"
        : e.Message;
}
