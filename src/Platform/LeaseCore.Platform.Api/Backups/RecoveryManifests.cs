using System.Globalization;
using System.Text.Json.Nodes;

namespace LeaseCore.Platform.Api.Backups;

/// <summary>
/// What a restore asks Kubernetes for (docs/operations.md, «Восстановление на момент времени»): a CloudNativePG cluster
/// of one instance raised from the source's object store at the moment, and a Job that copies the company's database
/// from it to the source cluster under the copy's name. Pure: the names and the source's spec in, the manifests out.
/// </summary>
public static class RecoveryManifests
{
    public const string Group = "postgresql.cnpg.io";

    public const string Version = "v1";

    public const string BarmanCloudPlugin = "barman-cloud.cloudnative-pg.io";

    /// <summary>The label every object of a restore carries, with the restore's name.</summary>
    public const string RestoreLabel = "leasecore.by/restore";

    /// <summary>The temporary cluster of the restore.</summary>
    public static string ClusterName(string restore) => $"pitr-{restore}";

    /// <summary>The Job that copies the database out of it.</summary>
    public static string JobName(string restore) => $"pitr-{restore}-copy";

    /// <summary>
    /// The recovery cluster: the source's image, storage and superuser secret, bootstrapped from its object store up to
    /// <paramref name="at"/>. It archives nothing: its WAL must not mix with the source's in the store.
    /// </summary>
    public static JsonObject RecoveryCluster(string restore, JsonNode source, BackupCluster origin, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(origin);
        var spec = source["spec"] ?? throw new InvalidOperationException($"У кластера {origin.Name} нет spec.");
        var cluster = new JsonObject
        {
            ["instances"] = 1,
            ["enableSuperuserAccess"] = true,
            ["storage"] = spec["storage"]?.DeepClone() ?? new JsonObject { ["size"] = "20Gi" },
            ["bootstrap"] = new JsonObject
            {
                ["recovery"] = new JsonObject
                {
                    ["source"] = "origin",
                    ["recoveryTarget"] = new JsonObject
                    {
                        ["targetTime"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture),
                    },
                },
            },
            ["externalClusters"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "origin",
                    ["plugin"] = new JsonObject
                    {
                        ["name"] = BarmanCloudPlugin,
                        ["parameters"] = new JsonObject { ["barmanObjectName"] = origin.ObjectStore, ["serverName"] = origin.Name },
                    },
                },
            },
        };
        foreach (var copied in new[] { "imageName", "imageCatalogRef", "superuserSecret", "postgresql", "resources" })
        {
            if (spec[copied] is { } value)
            {
                cluster[copied] = value.DeepClone();
            }
        }

        return new JsonObject
        {
            ["apiVersion"] = $"{Group}/{Version}",
            ["kind"] = "Cluster",
            ["metadata"] = Metadata(ClusterName(restore), restore),
            ["spec"] = cluster,
        };
    }

    /// <summary>
    /// The copy: <c>pg_dump</c> of the company's database on the recovery cluster, <c>pg_restore</c> into a new database
    /// on the source cluster. The image is the source's, so the tools match its PostgreSQL; the superuser's secret is the
    /// source's, and the recovery cluster restored the same password.
    /// </summary>
    public static JsonObject CopyJob(string restore, JsonNode source, BackupCluster origin, string database, string copy)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(origin);
        var spec = source["spec"]!;
        var image = (string?)spec["imageName"] ?? throw new InvalidOperationException($"У кластера {origin.Name} не задан imageName: копировать нечем.");
        var secret = (string?)spec["superuserSecret"]?["name"] ?? $"{origin.Name}-superuser";
        const string script =
            """
            pg_dump --format=custom --no-owner --no-privileges --host="$SOURCE_HOST" --dbname="$DATABASE" --file=/work/database.dump
            psql --host="$TARGET_HOST" --dbname=postgres -v ON_ERROR_STOP=1 -v copy="$COPY" <<'SQL'
            select format('drop database if exists %I with (force)', :'copy') \gexec
            select format('create database %I', :'copy') \gexec
            SQL
            pg_restore --no-owner --no-privileges --exit-on-error --host="$TARGET_HOST" --dbname="$COPY" /work/database.dump
            """;
        return new JsonObject
        {
            ["apiVersion"] = "batch/v1",
            ["kind"] = "Job",
            ["metadata"] = Metadata(JobName(restore), restore),
            ["spec"] = new JsonObject
            {
                ["backoffLimit"] = 1,
                ["ttlSecondsAfterFinished"] = 7 * 24 * 3600,
                ["template"] = new JsonObject
                {
                    ["metadata"] = new JsonObject { ["labels"] = new JsonObject { [RestoreLabel] = restore } },
                    ["spec"] = new JsonObject
                    {
                        ["restartPolicy"] = "Never",
                        ["containers"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["name"] = "copy",
                                ["image"] = image,
                                ["command"] = new JsonArray("bash", "-ec", script),
                                ["env"] = new JsonArray
                                {
                                    Env("SOURCE_HOST", $"{ClusterName(restore)}-rw"),
                                    Env("TARGET_HOST", $"{origin.Name}-rw"),
                                    Env("DATABASE", database),
                                    Env("COPY", copy),
                                    SecretEnv("PGUSER", secret, "username"),
                                    SecretEnv("PGPASSWORD", secret, "password"),
                                },
                                ["volumeMounts"] = new JsonArray { new JsonObject { ["name"] = "work", ["mountPath"] = "/work" } },
                            },
                        },
                        ["volumes"] = new JsonArray { new JsonObject { ["name"] = "work", ["emptyDir"] = new JsonObject() } },
                    },
                },
            },
        };
    }

    /// <summary>A full copy taken by hand, beside the schedule's.</summary>
    public static JsonObject Backup(string name, BackupCluster origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        return new JsonObject
        {
            ["apiVersion"] = $"{Group}/{Version}",
            ["kind"] = "Backup",
            ["metadata"] = new JsonObject { ["name"] = name },
            ["spec"] = new JsonObject
            {
                ["cluster"] = new JsonObject { ["name"] = origin.Name },
                ["method"] = "plugin",
                ["pluginConfiguration"] = new JsonObject { ["name"] = BarmanCloudPlugin },
            },
        };
    }

    private static JsonObject Metadata(string name, string restore) =>
        new() { ["name"] = name, ["labels"] = new JsonObject { [RestoreLabel] = restore } };

    private static JsonObject Env(string name, string value) => new() { ["name"] = name, ["value"] = value };

    private static JsonObject SecretEnv(string name, string secret, string key) => new()
    {
        ["name"] = name,
        ["valueFrom"] = new JsonObject { ["secretKeyRef"] = new JsonObject { ["name"] = secret, ["key"] = key } },
    };
}
