using System.Globalization;
using Aspire.Hosting.Kubernetes.Resources;
using YamlDotNet.Serialization;

/// <summary>
/// PostgreSQL of the Helm chart as a CloudNativePG cluster (docs/kubernetes.md, docs/operations.md «Резервные копии»): the
/// operator runs the instances, fails over to a replica, archives the WAL and takes the base backups into the object store
/// through the Barman Cloud plugin, and restores a cluster at a moment in time. Instead of the StatefulSet Aspire writes, the
/// chart gets the <c>Cluster</c>, its <c>ObjectStore</c> on RustFS and a daily <c>ScheduledBackup</c>. The Service keeps
/// its name and points at the primary, so every connection string of the chart stays as Aspire wrote it. The operator,
/// the plugin and cert-manager are the cluster's, installed once before the chart. Compose and <c>dotnet run</c> keep the
/// plain container.
/// </summary>
internal static class CloudNativePgExtensions
{
    /// <summary>The PostgreSQL image of the operator: 17 with contrib (ltree), without the in-tree Barman Cloud.</summary>
    public const string Image = "ghcr.io/cloudnative-pg/postgresql:17-standard-trixie";

    /// <summary>The CNPG-I plugin the backups go through.</summary>
    public const string BarmanCloudPlugin = "barman-cloud.cloudnative-pg.io";

    public static IResourceBuilder<PostgresServerResource> PublishAsCloudNativePg(
        this IResourceBuilder<PostgresServerResource> builder, IResourceBuilder<ContainerResource> objectStore)
    {
        var configuration = builder.ApplicationBuilder.Configuration;
        if (configuration["Deploy:Target"] != "kubernetes")
        {
            return builder;
        }

        // Publish-time sizing: CloudNativePG wants numbers where Helm would write a quoted string.
        var instances = int.Parse(configuration["Deploy:Postgres:Instances"] ?? "3", CultureInfo.InvariantCulture);
        var storage = configuration["Deploy:Postgres:Storage"] ?? "20Gi";
        var name = builder.Resource.Name;
        var store = $"{name}-backups";
        var credentials = $"{name}-backup-s3";

        return builder.PublishAsKubernetesService(service =>
        {
            // The superuser's secret in the shape CloudNativePG reads; its password is still the parameter every
            // connection string of the chart carries.
            var password = service.Secret!.StringData["POSTGRES_PASSWORD"];
            service.Secret.StringData.Clear();
            service.Secret.StringData["username"] = "postgres";
            service.Secret.StringData["password"] = password;
            service.Secret.Type = "kubernetes.io/basic-auth";
            service.ConfigMap = null;

            service.Workload = null;
            service.Service!.Spec.Selector.Clear();
            service.Service.Spec.Selector["cnpg.io/cluster"] = name;
            service.Service.Spec.Selector["cnpg.io/instanceRole"] = "primary";

            var cluster = new CustomResource("postgresql.cnpg.io/v1", "Cluster", name);
            cluster.Spec["instances"] = instances;
            cluster.Spec["imageName"] = Image;
            cluster.Spec["enableSuperuserAccess"] = true;
            cluster.Spec["superuserSecret"] = new Dictionary<string, object> { ["name"] = service.Secret.Metadata.Name };
            cluster.Spec["storage"] = new Dictionary<string, object> { ["size"] = storage };
            // wal_level is logical by default in CloudNativePG: a company's database can move to another cluster.
            // archive_timeout (5 min, fixed by the operator) bounds the data a restore can lose.
            cluster.Spec["plugins"] = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["name"] = BarmanCloudPlugin,
                    ["isWALArchiver"] = true,
                    ["parameters"] = new Dictionary<string, object> { ["barmanObjectName"] = store },
                },
            };
            service.AdditionalResources.Add(cluster);

            // The object store: RustFS of the chart (a real stand points it at its S3). Barman creates the bucket.
            var s3 = new Secret { Type = "Opaque" };
            s3.Metadata.Name = credentials;
            s3.StringData["ACCESS_KEY_ID"] = "{{ .Values.config.rustfs.rustfs_access_key }}";
            s3.StringData["ACCESS_SECRET_KEY"] = "{{ .Values.secrets.rustfs.rustfs_secret_key }}";
            service.AdditionalResources.Add(s3);

            var objectStoreResource = new CustomResource("barmancloud.cnpg.io/v1", "ObjectStore", store);
            objectStoreResource.Spec["retentionPolicy"] = configuration["Deploy:Postgres:Retention"] ?? "30d";
            objectStoreResource.Spec["configuration"] = new Dictionary<string, object>
            {
                ["destinationPath"] = $"s3://{configuration["Deploy:Postgres:Bucket"] ?? "postgres-backups"}/",
                ["endpointURL"] = $"http://{objectStore.Resource.Name}-service:9000",
                ["s3Credentials"] = new Dictionary<string, object>
                {
                    ["accessKeyId"] = new Dictionary<string, object> { ["name"] = credentials, ["key"] = "ACCESS_KEY_ID" },
                    ["secretAccessKey"] = new Dictionary<string, object> { ["name"] = credentials, ["key"] = "ACCESS_SECRET_KEY" },
                },
                ["wal"] = new Dictionary<string, object> { ["compression"] = "gzip" },
                ["data"] = new Dictionary<string, object> { ["compression"] = "gzip" },
            };
            // S3-compatible stores other than AWS reject the new default checksums of boto3 (plugin-barman-cloud#393).
            objectStoreResource.Spec["instanceSidecarConfiguration"] = new Dictionary<string, object>
            {
                ["env"] = new List<object>
                {
                    new Dictionary<string, object> { ["name"] = "AWS_REQUEST_CHECKSUM_CALCULATION", ["value"] = "when_required" },
                    new Dictionary<string, object> { ["name"] = "AWS_RESPONSE_CHECKSUM_VALIDATION", ["value"] = "when_required" },
                },
            };
            service.AdditionalResources.Add(objectStoreResource);

            // A full copy every night (02:00 UTC, six fields with seconds); the WAL between them is archived all the time.
            var schedule = new CustomResource("postgresql.cnpg.io/v1", "ScheduledBackup", $"{name}-daily");
            schedule.Spec["schedule"] = configuration["Deploy:Postgres:BackupSchedule"] ?? "0 0 2 * * *";
            schedule.Spec["backupOwnerReference"] = "self";
            schedule.Spec["immediate"] = true;
            schedule.Spec["method"] = "plugin";
            schedule.Spec["pluginConfiguration"] = new Dictionary<string, object> { ["name"] = BarmanCloudPlugin };
            schedule.Spec["cluster"] = new Dictionary<string, object> { ["name"] = name };
            service.AdditionalResources.Add(schedule);
        });
    }
    /// <summary>
    /// The platform drives the backups of the cluster (docs/operations.md): it reads their state, asks for copies and raises
    /// a recovery cluster with a copying Job for a restore; it sets the cluster's PostgreSQL settings in its spec. Its pods get a service account with exactly that in the namespace.
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithClusterBackups(
        this IResourceBuilder<ProjectResource> platform, IResourceBuilder<PostgresServerResource> postgres, string cluster)
    {
        if (platform.ApplicationBuilder.Configuration["Deploy:Target"] != "kubernetes")
        {
            return platform;
        }

        var name = postgres.Resource.Name;
        platform
            .WithEnvironment("Backups__Provider", "CloudNativePG")
            .WithEnvironment($"Backups__Clusters__{cluster}__Name", name)
            .WithEnvironment($"Backups__Clusters__{cluster}__ObjectStore", $"{name}-backups");
        var account = $"{platform.Resource.Name}-backups";
        return platform.PublishAsKubernetesService(service =>
        {
            service.Workload!.PodTemplate.Spec.ServiceAccountName = account;

            var serviceAccount = new ServiceAccountV1();
            serviceAccount.Metadata.Name = account;
            service.AdditionalResources.Add(serviceAccount);

            var role = new Role();
            // The chart writes a file per resource name: the three take names of their own.
            role.Metadata.Name = $"{account}-role";
            // patch: the PostgreSQL settings of the «Параметры» tab go into the cluster's spec.
            role.Rules.Add(Rule("postgresql.cnpg.io", ["clusters"], ["get", "list", "create", "delete", "patch"]));
            role.Rules.Add(Rule("postgresql.cnpg.io", ["backups"], ["get", "list", "create"]));
            role.Rules.Add(Rule("postgresql.cnpg.io", ["scheduledbackups"], ["get", "list"]));
            role.Rules.Add(Rule("barmancloud.cnpg.io", ["objectstores"], ["get", "list"]));
            role.Rules.Add(Rule("batch", ["jobs"], ["get", "list", "create", "delete"]));
            role.Rules.Add(Rule("", ["pods", "pods/log"], ["get", "list"]));
            service.AdditionalResources.Add(role);

            var binding = new RoleBinding();
            binding.Metadata.Name = $"{account}-binding";
            binding.RoleRef.ApiGroup = "rbac.authorization.k8s.io";
            binding.RoleRef.Kind = "Role";
            binding.RoleRef.Name = role.Metadata.Name;
            binding.Subjects.Add(new SubjectV1 { Kind = "ServiceAccount", Name = account, Namespace = "{{ .Release.Namespace }}" });
            service.AdditionalResources.Add(binding);
        });
    }

    private static PolicyRuleV1 Rule(string group, string[] resources, string[] verbs)
    {
        var rule = new PolicyRuleV1();
        rule.ApiGroups.Add(group);
        foreach (var resource in resources)
        {
            rule.Resources.Add(resource);
        }

        foreach (var verb in verbs)
        {
            rule.Verbs.Add(verb);
        }

        return rule;
    }
}

/// <summary>A resource of an operator (CloudNativePG, the Barman Cloud plugin) with a free-form spec.</summary>
internal sealed class CustomResource : BaseKubernetesResource
{
    public CustomResource(string apiVersion, string kind, string name)
        : base(apiVersion, kind)
    {
        Metadata.Name = name;
    }

    [YamlMember(Alias = "spec")]
    public Dictionary<string, object> Spec { get; } = [];
}
