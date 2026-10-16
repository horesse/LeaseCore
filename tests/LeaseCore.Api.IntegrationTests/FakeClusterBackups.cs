extern alias platform;

using Npgsql;
using platform::LeaseCore.Platform.Api.Backups;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The backups of the test's cluster <c>shared</c>: Kubernetes and CloudNativePG are not here, so the copy of a company at a
/// moment is its database as it is now, copied with <c>CREATE DATABASE … TEMPLATE</c>. Everything after it (the read-only
/// copy, LeaseCore's schema, the switch) is the platform's real saga; CloudNativePG's recovery itself is checked on kind
/// (tests/LeaseCore.Kubernetes.Tests).
/// </summary>
public sealed class FakeClusterBackups(string sharedConnectionString, DateTimeOffset firstPoint) : IClusterBackups
{
    public bool IsConfigured(string cluster) => cluster == "shared";

    public Task<ClusterBackupState> StateAsync(string cluster, CancellationToken ct) => Task.FromResult(IsConfigured(cluster)
        ? new ClusterBackupState(
            true, null, firstPoint, firstPoint, null, true, null, "30d", "0 0 2 * * *", null, "s3://postgres-backups/", "postgres:17", 1, 1,
            [new BackupRecord("postgres-daily-1", "completed", firstPoint, firstPoint.AddMinutes(1), true, null)])
        : ClusterBackupState.NotConfigured("Нет копий у кластера в тесте."));

    public Task<string> BackupNowAsync(string cluster, CancellationToken ct) => Task.FromResult($"postgres-manual-{DateTime.UtcNow:yyyyMMddHHmmss}");

    public async Task<RecoveryProgress> RecoverAsync(RecoveryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new NpgsqlConnectionStringBuilder(sharedConnectionString) { Pooling = false };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("select 1 from pg_database where datname = @name", connection))
        {
            exists.Parameters.AddWithValue("name", request.CopyDatabase);
            if (await exists.ExecuteScalarAsync(ct) is not null)
            {
                return new RecoveryProgress(RecoveryPhase.Ready, "Копия готова");
            }
        }

        // A template has no other sessions: the API's pools reconnect to the company's database at once, so a few tries.
        for (var attempt = 0; ; attempt++)
        {
            await using (var terminate = new NpgsqlCommand(
                "select count(pg_terminate_backend(pid)) from pg_stat_activity where datname = @db and pid <> pg_backend_pid()", connection))
            {
                terminate.Parameters.AddWithValue("db", request.Database);
                await terminate.ExecuteScalarAsync(ct);
            }

            try
            {
                await using var create = new NpgsqlCommand($"create database \"{request.CopyDatabase}\" template \"{request.Database}\"", connection);
                await create.ExecuteNonQueryAsync(ct);
                return new RecoveryProgress(RecoveryPhase.Copying, "Копия создана");
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ObjectInUse && attempt < 20)
            {
                await Task.Delay(100, ct);
            }
        }
    }

    public Task CleanupAsync(RecoveryRequest request, CancellationToken ct) => Task.CompletedTask;
}
