using System.Text.Json.Nodes;
using LeaseCore.Platform.Api.Backups;

namespace LeaseCore.UnitTests.Platform;

public sealed class RestoreTests
{
    private static readonly BackupCluster Origin = new() { Name = "postgres", ObjectStore = "postgres-backups" };

    private static readonly JsonNode Source = JsonNode.Parse(
        """
        {
          "spec": {
            "instances": 3,
            "imageName": "ghcr.io/cloudnative-pg/postgresql:17-standard-trixie",
            "superuserSecret": { "name": "postgres-secrets" },
            "storage": { "size": "20Gi" },
            "plugins": [{ "name": "barman-cloud.cloudnative-pg.io", "isWALArchiver": true, "parameters": { "barmanObjectName": "postgres-backups" } }]
          }
        }
        """)!;

    [Fact]
    public void The_copy_is_named_after_the_database_and_the_business_moment()
    {
        var minsk = TimeZoneInfo.FindSystemTimeZoneById("Europe/Minsk");
        var at = new DateTimeOffset(2026, 10, 8, 8, 25, 0, TimeSpan.Zero);

        Assert.Equal("lc_neman_1008_1125", TenantRestore.CopyName("lc_neman", at, minsk, 1));
        Assert.Equal("lc_neman_1008_1125_2", TenantRestore.CopyName("lc_neman", at, minsk, 2));
        Assert.True(TenantRestore.CopyName(new string('a', 63), at, minsk, 9).Length <= 63);
    }

    [Fact]
    public void The_recovery_cluster_is_raised_from_the_source_store_at_the_moment_and_archives_nothing()
    {
        var at = new DateTimeOffset(2026, 10, 8, 11, 25, 30, TimeSpan.FromHours(3));

        var cluster = RecoveryManifests.RecoveryCluster("neman-1", Source, Origin, at);

        Assert.Equal("pitr-neman-1", (string?)cluster["metadata"]!["name"]);
        Assert.Equal("neman-1", (string?)cluster["metadata"]!["labels"]![RecoveryManifests.RestoreLabel]);
        var spec = cluster["spec"]!;
        Assert.Equal(1, (int)spec["instances"]!);
        Assert.Equal("ghcr.io/cloudnative-pg/postgresql:17-standard-trixie", (string?)spec["imageName"]);
        Assert.Equal("postgres-secrets", (string?)spec["superuserSecret"]!["name"]);
        Assert.Equal("2026-10-08T08:25:30.000000Z", (string?)spec["bootstrap"]!["recovery"]!["recoveryTarget"]!["targetTime"]);
        var origin = spec["externalClusters"]![0]!;
        Assert.Equal((string?)spec["bootstrap"]!["recovery"]!["source"], (string?)origin["name"]);
        Assert.Equal("postgres-backups", (string?)origin["plugin"]!["parameters"]!["barmanObjectName"]);
        Assert.Equal("postgres", (string?)origin["plugin"]!["parameters"]!["serverName"]);
        Assert.Null(spec["plugins"]);
    }

    [Fact]
    public void The_copy_job_dumps_from_the_recovery_cluster_into_the_source_one()
    {
        var job = RecoveryManifests.CopyJob("neman-1", Source, Origin, "lc_neman", "lc_neman_1008_1125");

        var container = job["spec"]!["template"]!["spec"]!["containers"]![0]!;
        Assert.Equal("ghcr.io/cloudnative-pg/postgresql:17-standard-trixie", (string?)container["image"]);
        var env = container["env"]!.AsArray().ToDictionary(e => (string)e!["name"]!, e => e!);
        Assert.Equal("pitr-neman-1-rw", (string?)env["SOURCE_HOST"]["value"]);
        Assert.Equal("postgres-rw", (string?)env["TARGET_HOST"]["value"]);
        Assert.Equal("lc_neman_1008_1125", (string?)env["COPY"]["value"]);
        Assert.Equal("postgres-secrets", (string?)env["PGPASSWORD"]["valueFrom"]!["secretKeyRef"]!["name"]);
        Assert.Equal("Never", (string?)job["spec"]!["template"]!["spec"]!["restartPolicy"]);
    }

    [Fact]
    public void A_restore_reaches_only_the_window_of_the_backups()
    {
        var first = new DateTimeOffset(2026, 10, 1, 2, 0, 0, TimeSpan.Zero);
        var now = first.AddDays(10);
        var state = new ClusterBackupState(true, null, first, first, null, true, null, "30d", null, null, null, null, 3, 3, []);

        Assert.True(state.Reaches(first, now));
        Assert.True(state.Reaches(now, now));
        Assert.False(state.Reaches(first.AddSeconds(-1), now));
        Assert.False(state.Reaches(now.AddMinutes(1), now));
        Assert.False(ClusterBackupState.NotConfigured("нет").Reaches(now, now));
    }
}
